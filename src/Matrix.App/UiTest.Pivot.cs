// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Pivot tables: making one, arranging it anew, refreshing it, and those that come with a file.</summary>
internal sealed partial class UiTest
{
    private async Task Pivots()
    {
        await Part("a new pivot table", PivotMaking);
        await Part("arranging it", PivotArranging);
        await Part("old data", PivotRefreshing);
        await Part("its cells", PivotCells);
        await Part("pivot tables in files", PivotFiles);
        await Part("looks of pivot tables", PivotLooksSeen);
        await Part("more than adding up", PivotShowing);
        await Part("folding groups", PivotFolding);
        await Part("pivot tables of Excel", PivotsOfExcel);
    }

    private Point FoldButton(string cell)
    {
        A1.TryRange(cell, out var a);
        var r = View.Grid.RectOf(a.Row1, a.Col1)!.Value;
        return new Point(r.Right - 8, r.Bottom - 8);
    }

    private async Task PivotShowing()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.PivotCommand.Execute(null);
        await Settle();
        var line = PivotPanel.Values.Single();
        Same("ahogy van", line.Show?.Text, "a result is shown as it is at first");
        Check(!line.Shows.Any(s => s.Text.Contains("oszlopának", StringComparison.Ordinal)), "without columns nothing is said of them");
        Pick(line.Shows, "az egésznek hány százaléka", o => line.Show = o);
        await Settle();
        Same("Kategória|Összeg / Összeg %/Autó|37,5%/Étel|25,0%/Lakás|37,5%/Végösszeg|100,0%", Texts(PivotPanel.Sketch), "parts of the whole");
        PressPanel("Számoljon mást is");
        await Settle();
        PivotPanel.PutValue(1, new PivotAsk(3, PivotFunction.Sum, PivotShow.RunningTotal));
        await Settle();
        Same("Autó|37,5%|15000", Texts(PivotPanel.Sketch).Replace(" ", "", StringComparison.Ordinal).Split('/')[^4], "and beside them a running total");
        await Shot("pivot-shows-new", WholePanel);
        Pick(PivotPanel.Tops, "csak a 3 legnagyobb", o => PivotPanel.Top = o);
        Pick(PivotPanel.Tops, "mind", o => PivotPanel.Top = o);
        PivotPanel.PutValue(1, null);

        // Beside the list, on the same sheet.
        Same("új munkalapra|erre a munkalapra, a lista mellé", string.Join('|', PivotPanel.Goals.Select(g => g.Text)), "where it can go");
        Pick(PivotPanel.Goals, "erre a munkalapra, a lista mellé", o => PivotPanel.Goal = o);
        await Settle();
        PressPanel("Elkészítem");
        await Settle(300);
        Same((1, "F1"), (Book.Book.Sheets.Count, A1.Cell(Book.Place.Active.Row, Book.Place.Active.Col)), "it is made beside the list");
        Same("Kategória|Összeg / Összeg %/Autó|37,5%/Étel|25,0%/Lakás|37,5%/Végösszeg|100,0%", Seen("F1:G5"), "the parts are there");
        Check(Shell.Toast?.Contains("Munka1", StringComparison.Ordinal) == true, "it is said where: " + Shell.Toast);
        Check(PivotPanel is { IsTable: true, CanArrange: true, IsOld: false }, "the panel is about it");
        await Shot("pivot-beside");
        Pick(PivotPanel.Tops, "csak a 3 legnagyobb", o => PivotPanel.Top = o);
        PivotPanel.Top = new Option<PivotTop?>(new PivotTop(1), "");
        await Told();
        Check(Seen("F2:G5").StartsWith("Autó|50,0%/Lakás|50,0%/Végösszeg|100,0%", StringComparison.Ordinal), "only the largest; of two of the same size none is left out: " + Seen("F2:G5"));
        Same("csak a 1 legnagyobb", PivotPanel.Top?.Text, "the choice that is no usual one is offered, too");
        Pick(PivotPanel.Tops, "mind", o => PivotPanel.Top = o);
        await Told();
        // By ranges of the amounts, how many there are.
        Pick(PivotPanel.Rows[0].Columns, "Összeg", o => PivotPanel.Rows[0].Column = o);
        await Told();
        Check(PivotPanel.Rows[0].HasUnits && PivotPanel.Rows[0].Unit?.Text == "minden szám külön", "a few numbers stand by themselves");
        Check(PivotPanel.Rows[0].Units.Count is >= 3 and <= 7, "ranges are offered: " + string.Join(", ", PivotPanel.Rows[0].Units.Select(u => u.Text)));
        PivotPanel.Rows[0].Unit = PivotPanel.Rows[0].Units.First(u => u.Value.Step == 5000);
        await Told();
        Same("0-4999|5000-9999|10000-15000|Végösszeg", string.Join('|', Seen("F2:F5").Split('/')), "ranges of 5000");
        await Shot("pivot-ranges");
        Pick(PivotPanel.Rows[0].Columns, "Dátum", o => PivotPanel.Rows[0].Column = o);
        PivotPanel.Rows[0].Unit = PivotPanel.Rows[0].Units.First(u => u.Text == "hetente");
        await Told();
        Check(Shown("F1") == "Hét" && Shown("F2").Contains(" - ", StringComparison.Ordinal), "weeks: " + Shown("F2"));
        Usable("the panel of a pivot table with everything on it");
        foreach (var (theme, percent) in new[] { (ThemeChoice.Dark, 100), (ThemeChoice.Light, 250) })
        {
            host.Settings.Update(s => (s.TextScale, s.Theme) = (percent / 100.0, theme));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            await Shot($"pivot-shows-{theme}-{percent}".ToLowerInvariant(), WholePanel);
            Whole(View.SidePanel, $"the panel of a pivot table, {theme} {percent}");
        }
        host.Settings.Update(s => (s.TextScale, s.Theme) = (1, ThemeChoice.Light));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(300);
    }

    private async Task PivotFolding()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.PivotCommand.Execute(null);
        PivotPanel.PutBy(false, 1, new PivotPick(2));
        PivotPanel.MakeCommand.Execute(null);
        await Told();
        Book.ClosePanel();
        await Settle();
        var whole = Seen("A3:C15");
        Same("Autó", Shown("A4"), "groups with something below them");
        Check(Book.PivotFoldAt(3, 0) is { Folded: false } && Book.PivotFoldAt(3, 1) is null && Book.PivotFoldAt(4, 0) is null, "only their names fold");
        await Shot("pivot-fold-buttons");
        View.Grid.Press(FoldButton("A4"), false, 1, ModifierKeys.None);
        await Told();
        Same("Autó||15 000/Étel|Bolt", Seen("A4:C4") + "/" + Seen("A5:B5"), "a press on the button folds it away");
        Check(Book.PivotFoldAt(3, 0) is { Folded: true } && Shell.Toast?.Contains("Autó", StringComparison.Ordinal) == true, "it is said: " + Shell.Toast);
        Check(Book.OldPivotText is null, "the numbers are still those of the list");
        Check(Book.SpokenCell(3, 0).Contains("becsukott csoport", StringComparison.Ordinal), "a screen reader hears of it: " + Book.SpokenCell(3, 0));
        await Shot("pivot-folded");
        Go("A4");
        View.Grid.Press(Key.Right, ModifierKeys.Alt | ModifierKeys.Shift);
        await Told();
        Same(whole, Seen("A3:C15"), "Alt, Shift and the arrow open it again");
        View.Grid.Press(Key.Right, ModifierKeys.Alt | ModifierKeys.Shift);
        await Told();
        Same(whole, Seen("A3:C15"), "a second time nothing happens");
        View.Grid.Press(Key.Left, ModifierKeys.Alt | ModifierKeys.Shift);
        await Told();
        Check(Book.PivotFoldAt(3, 0) is { Folded: true }, "the other arrow folds it");
        var at = View.Grid.RectOf(3, 0)!.Value;
        View.Grid.Press(new Point(at.X + 6, at.Y + 6), false, 1, ModifierKeys.None);
        View.Grid.Press(new Point(at.X + 6, at.Y + 6), false, 2, ModifierKeys.None);
        await Told();
        Same(whole, Seen("A3:C15"), "two clicks on the name open it");
        var items = Ribbon.CellMenu(Book).Items.OfType<MenuItem>().ToList();
        Check(items.Any(i => i.Header?.ToString() == "Csoport becsukása") && items.Any(i => i.Header?.ToString() == "Minden csoport kinyitása"), "the right button offers it");
        items.First(i => i.Header?.ToString() == "Minden csoport becsukása").Command.Execute("all");
        await Told();
        Same("Autó||15 000/Étel||10 000/Lakás||15 000/Végösszeg||40 000", Seen("A4:C7"), "all of them at once");
        Shell.SaveCommand.CanExecute(null);
        Shell.UndoCommand.Execute(null);
        await Told();
        Same(whole, Seen("A3:C15"), "one step back");
        host.Settings.Update(s => (s.TextScale, s.Theme) = (2.5, ThemeChoice.Dark));
        Appearance.ApplyTheme(ThemeChoice.Dark);
        await Settle(300);
        await Shot("pivot-fold-250");
        host.Settings.Update(s => (s.TextScale, s.Theme) = (1, ThemeChoice.Light));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(300);
    }

    private async Task PivotsOfExcel()
    {
        var source = Path.Combine(host.Paths.DataDir, "pivots-excel.xlsx");
        Check(File.Exists(source), "the sample is there");
        var path = Path.Combine(OutDir, "pivots-excel.xlsx");
        File.Copy(source, path, true);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(400);
        Check(Book.Notice is null, "all of them are understood: " + Book.Notice);
        foreach (var name in new[] { "parts", "colours", "closed", "said again", "ranges" })
        {
            Book.Show(Book.Book.FindSheet(name)!);
            await Settle();
            await Shot("pivot-excel-" + name.Replace(' ', '-'));
            Check(Book.OldPivotText is null, name + " is up to date");
        }
        Book.Show(Book.Book.Sheets[0]);
        Go("D3");
        Type("99999");
        Book.Show(Book.Book.FindSheet("field")!);
        await Told();
        Check(Book.OldPivotText is not null, "a calculated field gets old like any other");
        Go("B8");
        Book.PivotCommand.Execute(null);
        await Told();
        Check(PivotPanel is { IsOld: true, IsOnlyFresh: false, CanArrange: true, Reason: null }, "the panel can refresh it and arrange it");
        await Shot("pivot-excel-panel");
        PressPanel("Frissítés");
        await Told();
        Check(Book.OldPivotText is null && PivotPanel.TableReason is null, "and does");
        Book.Show(Book.Book.FindSheet("closed")!);
        await Told();
        Book.RefreshOldCommand.Execute(null);
        await Told();
        Check(Book.PivotFoldAt(12, 1) is null || Book.OldPivotText is null, "refreshed, too");
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Check(Book.Notice is null && Book.Book.Sheets.SelectMany(s => s.Pivots.All).All(t => t.IsUnderstood), "opened again all are understood");
    }

    private PivotPanel PivotPanel => (PivotPanel)Book.Panel!;

    /// <summary>What a sheet shows from a cell on, row by row.</summary>
    private string Seen(string range)
    {
        A1.TryRange(range, out var a);
        return string.Join('/', Enumerable.Range(a.Row1, a.Rows).Select(r => string.Join('|', Enumerable.Range(a.Col1, a.Cols).Select(c => Book.Editor.Shown(Sheet, r, c).Replace((char)160, ' '))).TrimEnd('|')));
    }

    private static void Pick<T>(IReadOnlyList<Option<T>> options, string text, Action<Option<T>> set) => set(options.First(o => o.Text == text));

    private static string Texts(IEnumerable<PivotSketchRow> rows) => string.Join('/', rows.Select(r => string.Join('|', r.Cells.Select(c => c.Text.Replace((char)160, ' '))).TrimEnd('|')));

    /// <summary>A button of the panel, found by what it says, pressed as the user would.</summary>
    private void PressPanel(string text)
    {
        View.SidePanel.UpdateLayout();
        var button = All<ButtonBase>(View.SidePanel).FirstOrDefault(b => b.IsVisible && NameOf(b) == text);
        Check(button is { IsEnabled: true }, $"the panel has the button “{text}”");
        button?.Command?.Execute(button.CommandParameter);
    }

    private async Task PivotMaking()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("D2:D7");
        Book.FormatCommand.Execute("#,##0");
        Go("F20");
        Book.PivotCommand.Execute(null);
        await Settle();
        Check(PivotPanel is { HasNothing: true, IsNew: false }, "away from a list the panel says so");
        Go("B4");
        await Settle();
        Check(PivotPanel is { IsNew: true, IsTable: false }, "in the list it offers a new one");
        Same("Kategória|Összeg|összeg", $"{PivotPanel.Rows.Single().Column?.Text}|{PivotPanel.Values.Single().Column?.Text}|{PivotPanel.Values.Single().Function?.Text}", "it guesses what to group by and what to add up");
        Same("Kategória|Összeg / Összeg/Autó|15 000/Étel|10 000/Lakás|15 000/Végösszeg|40 000", Texts(PivotPanel.Sketch), "and shows it in small");
        await Shot("pivot-new");

        // By month, with the categories across.
        Pick(PivotPanel.Rows[0].Columns, "Dátum", o => PivotPanel.Rows[0].Column = o);
        Same("havonta", PivotPanel.Rows[0].Unit?.Text, "days are taken by month at once");
        Pick(PivotPanel.Across[0].Columns, "Kategória", o => PivotPanel.Across[0].Column = o);
        await Settle();
        Same("Összeg / Összeg||Kategória/Év|Hónap|Autó|Étel/2026|október||4 000/|november|15 000|2 500", string.Join('/', Texts(PivotPanel.Sketch).Split('/')[..5]), "the picture follows");
        await Shot("pivot-new-months");
        // The same column chosen in another place: they change places.
        Pick(PivotPanel.Rows[0].Columns, "Kategória", o => PivotPanel.Rows[0].Column = o);
        Same("Kategória|Dátum|havonta", $"{PivotPanel.Rows[0].Column?.Text}|{PivotPanel.Across[0].Column?.Text}|{PivotPanel.Across[0].Unit?.Text}", "a column chosen where another is changes places with it");
        Pick(PivotPanel.Across[0].Columns, Loc.Get("Pivot_NoColumn"), o => PivotPanel.Across[0].Column = o);
        await Settle();
        PressPanel("Bontás még valami szerint");
        await Settle();
        Same(2, PivotPanel.Rows.Count, "a second column to group by");
        Pick(PivotPanel.Rows[1].Columns, "Bolt", o => PivotPanel.Rows[1].Column = o);
        PressPanel("Számoljon mást is");
        await Settle();
        Same(2, PivotPanel.Values.Count, "a second result");
        Check(PivotPanel.Values[0].Column != PivotPanel.Values[1].Column || PivotPanel.Values[0].Function != PivotPanel.Values[1].Function, "and not the same one again");
        await Shot("pivot-new-whole", WholePanel);
        PressPanel("Elvétel: Bolt");
        await Settle();
        PivotPanel.Values[1].RemoveCommand.Execute(null);

        // A cell that is no day: it is told which one, and nothing can be made until then.
        Book.Editor.SetInput(Sheet, 3, 0, "tavaly");
        await Told();
        Pick(PivotPanel.Rows[0].Columns, "Dátum", o => PivotPanel.Rows[0].Column = o);
        await Settle();
        Check(PivotPanel.Problem?.Contains("A4", StringComparison.Ordinal) == true && !PivotPanel.MakeCommand.CanExecute(null), "a date that is none is pointed at: " + PivotPanel.Problem);
        await Shot("pivot-not-a-day");
        Book.Editor.SetInput(Sheet, 3, 0, "2026.11.02");
        await Told();
        Check(PivotPanel.Problem is null, "put right, it is ready");
        Same("Dátum|havonta", $"{PivotPanel.Rows[0].Column?.Text}|{PivotPanel.Rows[0].Unit?.Text}", "what was chosen is still chosen");

        var source = Sheet;
        PressPanel("Elkészítem új munkalapra");
        await Settle(300);
        Same("Kimutatás", Sheet.Name, "a sheet of its own");
        Same("Év|Hónap|Összeg / Összeg/2026|október|10 000/|november|26 500/|december|3 500/2026 összesen||40 000/Végösszeg||40 000", Seen("A3:C8"), "the results are there");
        Check(Book.IsInPivot && PivotPanel is { IsTable: true, IsOld: false, CanArrange: true }, "and the panel is about the new one now");
        await Shot("pivot-made");
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(Book.Book.Sheets.Count == 1 && Sheet == source && PivotPanel.IsNew, "one step back, and only the list is there");
        Shell.RedoCommand.Execute(null);
        await Told();
        Check(Book.Book.Sheets.Count == 2, "and forth again");
        Book.Show(Book.Book.Sheets[1]);
        await Told();
        Check(PivotPanel is { IsTable: true, Reason: null }, "the panel knows it");
        PressPanel("Ugrás az adatokhoz");
        await Settle();
        Same("Munka1|A1:D7", $"{Sheet.Name}|{A1.Range(Book.Place.Area)}", "the data is one press away");
    }

    private async Task PivotArranging()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.PivotCommand.Execute(null);
        PivotPanel.MakeCommand.Execute(null);
        await Told();
        Same("Kategória|Összeg / Összeg/Autó|15 000/Étel|10 000/Lakás|15 000/Végösszeg|40 000", Seen("A3:B7"), "made");
        PivotPanel.LargestFirst = true;
        await Told();
        // As in Excel: the very same order backwards, so of two equal ones the last comes first.
        Same("Lakás|15 000/Autó|15 000/Étel|10 000", Seen("A4:B6"), "the largest first");
        Pick(PivotPanel.Across[0].Columns, "Dátum", o => PivotPanel.Across[0].Column = o);
        await Told();
        await Shot("pivot-across");
        Same("Végösszeg", Shown("F4"), "the months stand across, and the total behind them");
        Pick(PivotPanel.Across[0].Units, "évente", o => PivotPanel.Across[0].Unit = o);
        await Told();
        Same("Összeg / Összeg|Év/Kategória|2026|Végösszeg", Seen("A3:C4"), "by year");
        Pick(PivotPanel.Across[0].Columns, Loc.Get("Pivot_NoColumn"), o => PivotPanel.Across[0].Column = o);
        await Told();

        // Leaving something out: a box for each item; the keyboard stays where it is.
        Pick(PivotPanel.FilterColumns, "Kategória", o => PivotPanel.FilterColumn = o);
        await Settle();
        Same("Autó|Lakás|Étel", string.Join('|', PivotPanel.Items.Select(i => i.Text).Order(StringComparer.Ordinal)), "the items to choose from");
        var boxes = All<CheckBox>(View.SidePanel).Where(b => b.DataContext is ColumnTick).ToList();
        Same(3, boxes.Count, "each has its box");
        PivotPanel.Items.First(i => i.Text == "Autó").IsOn = false;
        await Told();
        Same("Lakás|15 000/Étel|10 000/Végösszeg|25 000", Seen("A4:B6"), "unticked, it is left out at once");
        Check(All<CheckBox>(View.SidePanel).Where(b => b.DataContext is ColumnTick).SequenceEqual(boxes), "the boxes are still the same ones");
        PressPanel("Egyik sem");
        await Settle();
        Check(PivotPanel.ItemsProblem is not null && Shown("A4") == "Lakás", "nothing ticked: it is told, and nothing happens");
        await Shot("pivot-none-ticked");
        PivotPanel.Items.First(i => i.Text == "Étel").IsOn = true;
        await Told();
        Same("Étel|10 000/Végösszeg|10 000", Seen("A4:B5"), "until one is");
        Check(PivotPanel.ItemsProblem is null, "and the word is gone");
        PressPanel("Mind");
        await Told();
        Same("Végösszeg|40 000", Seen("A7:B7"), "everything again");

        // By a column nothing else is done with: the filter stands above the table.
        Pick(PivotPanel.FilterColumns, "Bolt", o => PivotPanel.FilterColumn = o);
        PivotPanel.Items.First(i => i.Text == "Gáz").IsOn = false;
        await Told();
        Same("Bolt|(Több tétel)", Seen("A1:B1"), "a filter above the table");
        Same("Végösszeg|31 000", Seen("A7:B7"), "the total follows");
        await Shot("pivot-filter");
        PressPanel("Ne szűrjön eszerint");
        await Told();
        Same("|40 000", Shown("A1") + "|" + Shown("B7").Replace((char)160, ' '), "taken away");
        var steps = 0;
        while (Book.Book.Sheets.Count > 1 && steps++ < 30)
        {
            Shell.UndoCommand.Execute(null);
            await Settle(20);
        }
        Check(Book.Book.Sheets.Count == 1 && steps is > 8 and < 14, $"every choice was a step of its own ({steps})");
        await Told();
        Check(PivotPanel.IsNew, "the panel went along");
    }

    private async Task PivotRefreshing()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.PivotCommand.Execute(null);
        PivotPanel.MakeCommand.Execute(null);
        await Told();
        Check(Book.OldPivotText is null && Book.RefreshOldCommand is not null, "a new one is up to date");
        Book.Show(Book.Book.Sheets[0]);
        Go("A8");
        Type("2026.12.24", Key.Tab);
        Type("Ajándék", Key.Tab);
        Type("Piac", Key.Tab);
        Type("12000");
        Go("D2");
        Type("5000");
        await Told();
        Check(Book.OldPivotText is null, "beside the list nothing is said");
        Book.Show(Book.Book.Sheets[1]);
        await Told();
        Check(Book.OldPivotText is not null && PivotPanel.IsOld, "on the sheet of the table it is told that it is old");
        await Shot("pivot-old");
        var bar = (FrameworkElement)View.FindName("OldPivotBar");
        Check(bar.IsVisible, "above the sheet, with a button");
        ((Button)View.FindName("RefreshOldButton")).Command.Execute(null);
        await Told();
        Same("Kategória|Összeg / Összeg/Ajándék|12 000/Autó|15 000/Étel|11 000/Lakás|15 000/Végösszeg|53 000", Seen("A3:B8"), "one press, and the new row is in it, too");
        Check(!bar.IsVisible && !PivotPanel.IsOld, "nothing more to tell");
        Check(Shell.Toast?.Contains('1') == true, "how much the list has grown is said: " + Shell.Toast);
        await Shot("pivot-refreshed");
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(bar.IsVisible, "undone, it is old again");
        Book.LeaveOldCommand.Execute(null);
        await Settle();
        Check(!bar.IsVisible, "the word can be put away");
        Book.ClosePanel();
        Book.Show(Book.Book.Sheets[0]);
        Go("D3");
        Type("1");
        Book.Show(Book.Book.Sheets[1]);
        await Told();
        Check(!bar.IsVisible, "and it stays away");
        Go("B5");
        Book.PivotRefreshCommand.Execute(null);
        await Told();
        Same("Végösszeg|47 001", Seen("A8:B8"), "the menu refreshes it as well");

        // With something in the way it is told what, and nothing is lost.
        Go("A10");
        Type("Fontos!");
        Book.Show(Book.Book.Sheets[0]);
        Fill("A9", ["2026.12.25", "Zene", "Piac", "10"], ["2026.12.26", "Kert", "Piac", "20"]);
        Book.Show(Book.Book.Sheets[1]);
        Go("B5");
        Book.PivotRefreshCommand.Execute(null);
        await Settle();
        Check(Shell.Toast?.Contains("A10", StringComparison.Ordinal) == true, "no room: " + Shell.Toast);
        Same("Végösszeg|47 001/|/Fontos!", Seen("A8:B8") + "/" + Seen("A9:B9") + "|/" + Shown("A10"), "everything is as it was");
        await Shot("pivot-no-room");
    }

    private async Task PivotCells()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.PivotCommand.Execute(null);
        PivotPanel.MakeCommand.Execute(null);
        await Told();
        Book.ClosePanel();
        var before = Seen("A1:D9");
        Go("B5");
        Check(!Book.MayType(), "nothing can be typed over a result");
        await Shot("pivot-typing-refused");
        Book.ClearCommand.Execute(null);
        Book.CutCommand.Execute(null);
        await Settle();
        Same(before, Seen("A1:D9"), "a part of it cannot be deleted or cut");
        var menu = Ribbon.CellMenu(Book);
        var items = menu.Items.OfType<MenuItem>().Select(i => i.Header?.ToString()).Where(t => t?.Contains("imutatás", StringComparison.Ordinal) == true).ToList();
        Same("Kimutatás frissítése|Kimutatás beállítása…|Kimutatásdiagram…|Kimutatás törlése", string.Join('|', items), "the right button offers what can be done");

        // Copied, its cells are ordinary ones elsewhere.
        Go("A3:B7");
        Book.CopyCommand.Execute(null);
        Go("E3");
        Book.PasteCommand.Execute(null);
        await Told();
        Same(Seen("A3:B7"), Seen("E3:F7"), "copied beside it");
        Check(Sheet.Pivots.All.Count == 1, "as plain cells");
        // A chart of it.
        Go("B5");
        Book.ChartCommand.Execute(null);
        await Told();
        Same("Kimutatás: A3:B7", (Book.Panel as NewChartPanel)?.SourceText, "it will show the table");
        ((NewChartPanel)Book.Panel!).MakeCommand.Execute(null);
        await Told();
        await Shot("pivot-chart");
        Check(Book.PicturesOf(Sheet).Single(p => p.Chart is not null).Chart is { Chart.IsTied: true, Data.Series: [{ Values.Count: 3 }] }, "a chart can be made of it, and the total is not taken for one of the items");
        Shell.UndoCommand.Execute(null);

        // The whole of it selected: Delete takes it away; the panel open.
        Go("B5");
        Book.PivotCommand.Execute(null);
        await Settle();
        Go("A1:B8");
        Book.ClearCommand.Execute(null);
        await Told();
        Check(Sheet.Pivots.IsEmpty && Shown("A3").Length == 0 && Shown("E3").Length > 0, "all of it selected, it can be deleted");
        Shell.UndoCommand.Execute(null);
        await Told();
        Check(Sheet.Pivots.All.Count == 1 && Seen("A3:B7") == Seen("E3:F7"), "and brought back");
        Go("B5");
        await Told();
        PressPanel("Legyen sima lista");
        await Told();
        Check(Sheet.Pivots.IsEmpty && Book.Panel is null && Seen("A3:B7") == Seen("E3:F7"), "as plain cells the numbers stay");
        await Shot("pivot-plain");
        Go("B4");
        Type("1");
        Same("1", Shown("B4"), "and can be changed");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Told();
        Go("B5");
        Book.PivotDeleteCommand.Execute(null);
        await Told();
        Check(Sheet.Pivots.IsEmpty && Shown("A3").Length == 0, "the menu deletes it");
        // Cutting the list: the table goes on knowing where it is.
        Shell.UndoCommand.Execute(null);
        await Told();
        Book.Show(Book.Book.Sheets[0]);
        Go("A1:D7");
        Book.CutCommand.Execute(null);
        Go("H11");
        Book.PasteCommand.Execute(null);
        Go("K12");
        Type("4001");
        await Told();
        Book.Show(Book.Book.Sheets[1]);
        await Told();
        Check(Book.OldPivotText is not null, "the list was moved: its table still belongs to it");
        Book.RefreshOldCommand.Execute(null);
        await Told();
        Same("Végösszeg|40 001", Seen("A7:B7"), "and is worked out from the new place");
    }

    private async Task PivotFiles()
    {
        foreach (var name in new[] { "pivots.xlsx", "pivot-other.xlsx" })
        {
            var source = Path.Combine(host.Paths.DataDir, name);
            if (!File.Exists(source))
            {
                Check(false, $"{name} is there");
                continue;
            }
            var path = Path.Combine(OutDir, name);
            File.Copy(source, path, true);
            await NewBook();
            await Shell.OpenAsync(path);
            await Settle(400);
            Book.Show(Book.Book.FindSheet("Kimutatás")!);
            await Told();
            await Shot(Path.GetFileNameWithoutExtension(name));
            Go("B6");
            Book.PivotCommand.Execute(null);
            await Told();
            await Shot(Path.GetFileNameWithoutExtension(name) + "-panel");
            if (name == "pivots.xlsx")
            {
                Check(Book.Notice is null, "a table that is understood is not mentioned when the file opens");
                Check(PivotPanel is { Reason: null, CanArrange: true, IsOld: false }, "it can be arranged anew");
                Same("Régió,Termék|Év|Ár", $"{string.Join(',', PivotPanel.Rows.Select(r => r.Column?.Text))}|{PivotPanel.Across.Single().Column?.Text}|{PivotPanel.Values.Single().Column?.Text}", "the panel shows how it is arranged");
                Book.Show(Book.Book.Sheets[0]);
                Go("D2");
                Type("110");
                Book.Show(Book.Book.FindSheet("Kimutatás")!);
                Book.RefreshOldCommand.Execute(null);
                await Told();
                Same("Végösszeg|136,5|23|159,5", Seen("A12:D12"), "it is refreshed");
                Shell.SaveCommand.Execute(null);
                await Until(() => IsFree && !Book.Book.History.IsDirty, "saved");
                await NewBook();
                await Shell.OpenAsync(path);
                await Settle(300);
                Book.Show(Book.Book.FindSheet("Kimutatás")!);
                await Told();
                Same("Végösszeg|136,5|23|159,5", Seen("A12:D12"), "opened again it shows the new numbers");
                Check(Book.OldPivotText is null && Book.Notice is null, "and there is nothing to tell");
            }
            else
            {
                Check(Book.Notice?.Contains("kimutatás", StringComparison.Ordinal) == true, "one that is not understood is mentioned: " + Book.Notice);
                Check(PivotPanel is { IsTable: true, CanArrange: false } && PivotPanel.TableReason?.Length > 10 && !PivotPanel.RefreshCommand.CanExecute(null), "the panel says why it cannot be refreshed: " + PivotPanel.TableReason);
                Go("B6");
                Book.PivotRefreshCommand.Execute(null);
                await Settle();
                Same(PivotPanel.TableReason, Shell.Toast, "and so does the menu");
            }
        }
    }

    private async Task PivotLooksSeen()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("D2:D7");
        Book.FormatCommand.Execute("#,##0 \"Ft\"");
        Go("B4");
        Book.PivotCommand.Execute(null);
        Pick(PivotPanel.Rows[0].Columns, "Dátum", o => PivotPanel.Rows[0].Column = o);
        Pick(PivotPanel.Across[0].Columns, "Kategória", o => PivotPanel.Across[0].Column = o);
        foreach (var made in new[] { false, true })
        {
            if (made)
            {
                // With the largest letters the panel lies over the sheet: it makes way for what has been made.
                host.Settings.Update(s => s.TextScale = 2.5);
                await Settle(300);
                Check(PivotPanel.IsOverSheet, "the panel lies over the sheet");
                PivotPanel.MakeCommand.Execute(null);
                await Told();
                Check(Book.Panel is null && Book.IsInPivot, "the new table is seen, not the panel");
                await Shot("pivot-made-250");
                Shell.UndoCommand.Execute(null);
                await Told();
                host.Settings.Update(s => s.TextScale = 1);
                await Settle(300);
                Go("B4");
                Book.PivotCommand.Execute(null);
                Pick(PivotPanel.Rows[0].Columns, "Dátum", o => PivotPanel.Rows[0].Column = o);
                Pick(PivotPanel.Across[0].Columns, "Kategória", o => PivotPanel.Across[0].Column = o);
                PivotPanel.MakeCommand.Execute(null);
                await Told();
            }
            foreach (var (theme, percent) in new[] { (ThemeChoice.Light, 100), (ThemeChoice.Dark, 100), (ThemeChoice.Neon, 100), (ThemeChoice.Light, 250), (ThemeChoice.Dark, 250) })
            {
                host.Settings.Update(s => (s.TextScale, s.Theme) = (percent / 100.0, theme));
                Appearance.ApplyTheme(theme);
                await Settle(300);
                var name = $"pivot-{(made ? "table" : "new")}-{theme}-{percent}".ToLowerInvariant();
                await Shot(name);
                if (theme == ThemeChoice.Light)
                {
                    await Shot(name + "-whole", WholePanel);
                }
                Whole(View.SidePanel, name);
            }
            host.Settings.Update(s => (s.TextScale, s.Theme) = (1, ThemeChoice.Light));
            Appearance.ApplyTheme(ThemeChoice.Light);
        }
        Book.ClosePanel();
        await Shot("pivot-table-alone");
        // In English, too: a new table speaks the language of the program, one that is there keeps its words.
        Loc.Instance.SetLanguage("en");
        Go("B5");
        Book.PivotCommand.Execute(null);
        await Told();
        Same("Végösszeg", Shown("A9"), "a table keeps the words it was made with");
        await Shot("pivot-english-whole", WholePanel);
        Whole(View.SidePanel, "the panel of a pivot table in English");
        Book.Show(Book.Book.Sheets[0]);
        Go("B4");
        await Told();
        PivotPanel.MakeCommand.Execute(null);
        await Told();
        Check(Seen("A3:A12").Contains("Grand Total", StringComparison.Ordinal), "a new one is made in English");
        await Shot("pivot-english");
        Loc.Instance.SetLanguage("hu");
        await Settle();
    }
}
