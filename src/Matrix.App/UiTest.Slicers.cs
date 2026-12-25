// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using Matrix.Common.Localization;
using Matrix.Common.Settings;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Slicers;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Slicers and timelines: made with the panel, pressed with the mouse, used with the keyboard, saved and opened again.</summary>
internal sealed partial class UiTest
{
    private async Task Slicers()
    {
        await Part("a slicer of a table", SlicerOfATable);
        await Part("slicers of pivot tables", SlicersOfPivots);
        await Part("a timeline", TimelineInTheWindow);
        await Part("one slicer for two", SlicerForTwo);
        await Part("looks of slicers", SlicerLooks);
        await Part("slicers of Excel", SlicersOfExcel);
    }

    private SlicerPanel SlicerPanel => (SlicerPanel)Book.Panel!;

    private PictureInfo SlicerNamed(string name) => Book.PicturesOf(Sheet).Single(p => p.Name == name);

    /// <summary>The middle of an item, a month or a button of a slicer on the sheet.</summary>
    private Point SliceAt(string name, string item)
    {
        var info = SlicerNamed(name);
        var now = info.Slicer!.Info;
        var (picture, _) = View.Grid.SlicerOf(info)!.Value;
        var box = Enum.TryParse<SlicePart>(item, out var part) ? picture.Boxes.Single(b => b.Part == part)
            : picture.Boxes.First(b => b.Part == SlicePart.Item && (now.IsTimeline ? now.Time[b.Index].Above + " " + now.Time[b.Index].Name : SlicerInfo.NameOf(now.Items[b.Index])) == item);
        var r = View.Grid.RectOf(info, box)!.Value;
        return new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2));
    }

    private async Task PressSlice(string name, string item, ModifierKeys keys = ModifierKeys.None, string? to = null)
    {
        var from = SliceAt(name, item);
        View.Grid.Press(from, false, 1, keys);
        if (to is not null)
        {
            var end = SliceAt(name, to);
            View.Grid.Move(new Point((from.X + end.X) / 2, (from.Y + end.Y) / 2));
            View.Grid.Move(end);
        }
        View.Grid.Release(to is null ? from : SliceAt(name, to), keys.HasFlag(ModifierKeys.Control));
        await Settle();
    }

    private string Chosen(string name) => SlicerNamed(name).Slicer!.Info.Said(Book.Book.Culture);

    private string VisibleRows(int last) => string.Join(",", Enumerable.Range(1, last - 1).Where(r => !Sheet.Cells.Props(r).Hidden).Select(r => r + 1));

    private async Task SlicerOfATable()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("H20");
        Book.SlicerCommand.Execute(null);
        await Settle();
        Check(SlicerPanel is { IsNew: true, HasSource: false, Reason: not null }, "without a table the panel says what to do");
        await Shot("slicer-nothing");
        Go("B4");
        Book.TableCommand.Execute(null);
        await Settle();
        Book.SlicerCommand.Execute(null);
        await Settle();
        Check(SlicerPanel is { IsNew: true, HasSource: true, Reason: null }, "in a table it offers its columns: " + string.Join(", ", SlicerPanel.Columns));
        Check(SlicerPanel.Columns.All(c => !c.HasDays), "a table has no timelines");
        Usable("the panel for a new slicer");
        await Shot("slicer-new");
        PressPanel(SlicerPanel.Columns.Single(c => c.Name == "Kategória").Spoken);
        await Settle();
        Check(SlicerPanel is { IsNew: false, IsSlicer: true, Works: true }, "the panel shows the new one");
        Same("Kategória", Book.ChosenPicture?.Name, "it is chosen");
        Same(3, SlicerPanel.Items.Count, "with its items");
        var before = View.Grid.RectOf(SlicerNamed("Kategória"))!.Value;
        await Shot("slicer-made");

        await PressSlice("Kategória", "Étel");
        Same("Étel", Chosen("Kategória"), "a press chooses one");
        Check(Enumerable.Range(1, 6).All(r => Sheet.Cells.Props(r).Hidden == (Book.Editor.Shown(Sheet, r, 1) != "Étel")), "only its rows are shown: " + VisibleRows(7));
        var after = View.Grid.RectOf(SlicerNamed("Kategória"))!.Value;
        Check(Math.Abs(after.Height - before.Height) < 2 && Math.Abs(after.Width - before.Width) < 2, $"it keeps its size though rows under it are hidden ({before.Size} {after.Size})");
        Check(View.Grid.LastTold.Contains("Étel", StringComparison.Ordinal), "a screen reader hears of it: " + View.Grid.LastTold);
        Same("Étel", SlicerPanel.Said, "the panel says the same");
        await Shot("slicer-pressed");
        await PressSlice("Kategória", "Lakás", ModifierKeys.Control);
        Same("Étel, Lakás", Chosen("Kategória"), "with Ctrl another one comes to it");
        await PressSlice("Kategória", "Étel", ModifierKeys.Control);
        Same("Lakás", Chosen("Kategória"), "and goes again");
        await PressSlice("Kategória", "Clear");
        Same("minden", Chosen("Kategória"), "everything is shown again");
        Same("2,3,4,5,6,7", VisibleRows(7), "all rows, too");
        await PressSlice("Kategória", "Several");
        await PressSlice("Kategória", "Autó");
        await PressSlice("Kategória", "Lakás");
        Same("Autó, Lakás", Chosen("Kategória"), "with the button for several every press adds one");
        await PressSlice("Kategória", "Several");
        await PressSlice("Kategória", "Autó", to: "Étel");
        Same("Autó, Étel", Chosen("Kategória"), "drawn over two, both are chosen");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("Autó, Lakás", Chosen("Kategória"), "a press is one step to take back");

        // The same in the panel, with check boxes.
        Book.ChoosePicture(SlicerNamed("Kategória"));
        await Settle();
        SlicerPanel.Items.Single(i => i.Key == "Autó").IsOn = false;
        await Settle();
        Same("Lakás", Chosen("Kategória"), "a mark taken away in the panel");
        SlicerPanel.Items.Single(i => i.Key == "Lakás").IsOn = false;
        await Settle();
        Same("minden", Chosen("Kategória"), "nothing left chosen means everything");
        Check(SlicerPanel.Items.All(i => i.IsOn), "and all are marked");

        // The window itself is moved like a picture, and the keys work on it.
        var at = View.Grid.RectOf(SlicerNamed("Kategória"))!.Value;
        View.Grid.Press(new Point(at.X + 30, at.Y + 12), false, 1, ModifierKeys.None);
        View.Grid.Move(new Point(at.X + 60, at.Y + 40));
        View.Grid.Move(new Point(at.X + 90, at.Y + 62));
        View.Grid.Release(new Point(at.X + 90, at.Y + 62));
        await Settle();
        var moved = View.Grid.RectOf(SlicerNamed("Kategória"))!.Value;
        Check(Math.Abs(moved.X - at.X - 60) < 3 && Math.Abs(moved.Y - at.Y - 50) < 3 && Math.Abs(moved.Height - at.Height) < 3, $"drawn by its heading it moves ({at} {moved})");
        Check(View.Grid.Editor.Session is null, "nothing is being typed");
        Book.ClosePanel();
        Check(View.Grid.Editor.Session is null, "nor after the panel is closed");
        View.Grid.Press(Key.Enter, ModifierKeys.None);
        Check(View.Grid.Editor.Session is null, "nor after Enter");
        await Settle();
        Check(Book.Panel is SlicerPanel, "Enter opens the panel for it");
        Check(View.Grid.Editor.Session is null, "nothing is being typed with the panel open");
        SlicerPanel.Caption = "Mire ment el?";
        SlicerPanel.Commit();
        Pick(SlicerPanel.ColumnChoices, "2", o => SlicerPanel.ColumnCount = o);
        SlicerPanel.ColorCommand.Execute(SlicerPanel.Colors[3]);
        await Settle();
        Check(SlicerNamed("Kategória").Slicer!.Slicer is { Caption: "Mire ment el?", Columns: 2, Style: "SlicerStyleLight4" }, "heading, columns and colour can be set");
        Usable("the panel of a slicer");
        await Shot("slicer-set-up");

        // Saved and opened again.
        await PressSlice("Kategória", "Lakás");
        var path = Path.Combine(OutDir, "slicer.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Check(Book.Notice is null, "nothing is said to be unknown: " + Book.Notice);
        Same("Lakás", Chosen("Kategória"), "the slicer is in the file with what is chosen");
        Book.ChoosePicture(SlicerNamed("Kategória"));
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        await Settle();
        Check(Book.PicturesOf(Sheet).Count == 0 && Book.Book.Slicers.Caches.Count == 0, "Delete takes it away");
        Check(VisibleRows(7) != "2,3,4,5,6,7", "what was shown stays shown");
    }

    private async Task SlicersOfPivots()
    {
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.Do(() => Book.Editor.AddPivot(Book.Editor.PivotSourceOf(Book.Editor.ListAt(Sheet, Area.Of(3, 1))), new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(3)] }, "Kimutatás"));
        Book.Show(Book.Book.Sheets[1]);
        await Settle();
        var all = Seen("A3:B7");
        Go("A5");
        Book.SlicerCommand.Execute(null);
        await Settle();
        Check(SlicerPanel.Columns.Count(c => c.HasDays) == 1, "of a pivot table days can be a timeline");
        await Shot("slicer-new-pivot");
        PressPanel(SlicerPanel.Columns.Single(c => c.Name == "Bolt").Spoken);
        await Settle();
        var shop = SlicerNamed("Bolt").Slicer!.Info.Items[0].Name;
        await PressSlice("Bolt", shop);
        Check(Seen("A3:B7") != all, "the table shows less: " + Seen("A3:B7"));
        await Shot("slicer-pivot");
        PressPanel("Még egy szeletelő");
        await Settle();
        Check(SlicerPanel.IsNew, "another one can be made at once");
        PressPanel(SlicerPanel.Columns.Single(c => c.Name == "Kategória").Spoken);
        await Settle();
        var (a, b) = (View.Grid.RectOf(SlicerNamed("Bolt"))!.Value, View.Grid.RectOf(SlicerNamed("Kategória"))!.Value);
        Check(!a.IntersectsWith(b), $"it does not lie over the first one ({a} {b})");
        Check(SlicerNamed("Kategória").Slicer!.Info.Items.Any(i => !i.HasData), "it tells what has nothing in that shop");
        await Shot("slicer-two");
        await PressSlice("Bolt", "Clear");
        Same(all, Seen("A3:B7"), "without a choice it is as before");

        // New data: the bar above the sheet, then the refresh; the choice stays.
        await PressSlice("Bolt", shop);
        var had = Seen("A3:B7");
        Book.Show(Book.Book.Sheets[0]);
        Go("C4");
        Type("Új bolt");
        Book.Show(Book.Book.Sheets[1]);
        await Told();
        Check(Book.OldPivotText is not null, "new data is noticed");
        Book.RefreshOldCommand.Execute(null);
        await Told();
        Same(shop, Chosen("Bolt"), "refreshed, the same shop is chosen");
        Check(SlicerNamed("Bolt").Slicer!.Info.Items.Any(i => i is { Name: "Új bolt", IsOn: false }), "the new one is offered");
        Check(had.Length > 0 && Shell.Toast?.Contains("Új bolt", StringComparison.Ordinal) == true, "and said to be left out: " + Shell.Toast);
    }

    private async Task TimelineInTheWindow()
    {
        await NewBook();
        Fill("A1", ["Nap", "Kinek", "Mennyi"], [new DateTime(2025, 11, 5), "Anna", 100], [new DateTime(2025, 12, 24), "Béla", 200], [new DateTime(2026, 1, 3), "Anna", 300], [new DateTime(2026, 2, 14), "Csilla", 400], [new DateTime(2026, 2, 20), "Béla", 500]);
        Book.Do(() => Book.Editor.AddPivot(Book.Editor.PivotSourceOf(Book.Editor.ListAt(Sheet, Area.Of(3, 1))), new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(2)] }, "Kimutatás"));
        Book.Show(Book.Book.Sheets[1]);
        Go("A5");
        Book.SlicerCommand.Execute(null);
        await Settle();
        PressPanel(SlicerPanel.Columns.Single(c => c.Name == "Nap").SpokenTime);
        await Settle();
        Check(SlicerPanel is { IsTimeline: true, Works: true }, "a timeline is made");
        Same("Idősor", SlicerPanel.Title, "and called so");
        await Shot("timeline-made");
        SlicerNamed("Nap").Slicer!.State.First = 9;
        View.Grid.InvalidateVisual();
        await Settle();
        await PressSlice("Nap", "2025 dec", to: "2026 jan");
        Same("2025. december – 2026. január", Chosen("Nap"), "drawn over two months");
        Same("Kinek|Összeg / Mennyi/Anna|300/Béla|200/Végösszeg|500", Seen("A3:B6"), "the table has only these");
        await Shot("timeline-drawn");
        PressPanel("Későbbi");
        await Settle();
        Same("2026. február – 2026. március", Chosen("Nap"), "as many months later");
        Same("Kinek|Összeg / Mennyi/Béla|500/Csilla|400/Végösszeg|900", Seen("A3:B6"), "with their numbers");
        SlicerPanel.From = "2026.02.15";
        SlicerPanel.To = "2026.02.28";
        PressPanel("Ezek a napok látszódjanak");
        await Settle();
        Same("Kinek|Összeg / Mennyi/Béla|500/Végösszeg|500", Seen("A3:B5"), "days can be typed in");
        SlicerPanel.From = "2026.02.0";
        Go("B4");
        Go("B5");
        await Settle();
        Same("2026.02.0", SlicerPanel.From, "what is being typed outlasts a look at a cell");
        SlicerPanel.From = "akármi";
        PressPanel("Ezek a napok látszódjanak");
        await Settle();
        Check(Shell.Toast?.Contains("dátum", StringComparison.Ordinal) == true, "what is no day is refused: " + Shell.Toast);
        Pick(SlicerPanel.Levels, "Negyedév", o => SlicerPanel.Level = o);
        await Settle();
        Same(TimeLevel.Quarters, SlicerNamed("Nap").Slicer!.Slicer.Level, "by quarters");
        await Shot("timeline-quarters");
        Pick(SlicerPanel.Levels, "Nap", o => SlicerPanel.Level = o);
        await Settle();
        await Shot("timeline-days");
        Usable("the panel of a timeline");
        await PressSlice("Nap", "Clear");
        Same("minden nap", Chosen("Nap"), "all days again");
        // As a screen reader does it, with the sheet scrolled away from under it.
        var info = SlicerNamed("Nap");
        var (seen, _) = View.Grid.SlicerOf(info)!.Value;
        var at = info.Slicer!.State.First;
        View.Grid.PressSlice(info, seen.Boxes.Single(b => b.Part == SlicePart.On));
        Check(info.Slicer.State.First > seen.First, $"on it goes without a mouse: {seen.First}, {info.Slicer.State.First}");
        View.Grid.PressSlice(info, seen.Boxes.First(b => b.Part == SlicePart.Item));
        await Settle();
        Check(Chosen("Nap") != "minden nap", "an item is pressed without a mouse: " + Chosen("Nap"));
        View.Grid.PressSlice(SlicerNamed("Nap"), new SliceBox(SlicePart.Clear, 0, 0, 0, 0, 0));
        await Settle();
        Same("minden nap", Chosen("Nap"), "and all days are back");
        SlicerNamed("Nap").Slicer!.State.First = at;
        View.Grid.InvalidateVisual();
        await Settle();
        // The wheel turns the timeline when the mouse is over it.
        var first = View.Grid.SlicerOf(SlicerNamed("Nap"))!.Value.Picture.First;
        Check(View.Grid.TurnSlicer(SliceAt("Nap", "On"), 1) && View.Grid.SlicerOf(SlicerNamed("Nap"))!.Value.Picture.First > first, "the wheel goes on");
        await PressSlice("Nap", "Back");
        Same(0, View.Grid.SlicerOf(SlicerNamed("Nap"))!.Value.Picture.First, "the arrow goes back");
    }

    private async Task SlicerForTwo()
    {
        await NewBook();
        Fill("A1", Costs);
        var list = Book.Editor.PivotSourceOf(Book.Editor.ListAt(Sheet, Area.Of(3, 1)));
        Book.Do(() => Book.Editor.AddPivot(list, new PivotPlan { Rows = [new PivotBy(1)], Values = [new PivotAsk(3)] }, "Egyik"));
        Book.Do(() => Book.Editor.AddPivot(list, new PivotPlan { Rows = [new PivotBy(0, PivotUnit.Months)], Values = [new PivotAsk(3)] }, "Másik", (Book.Book.Sheets[1], new CellPos(14, 0))));
        Book.Show(Book.Book.Sheets[1]);
        Go("A5");
        Book.SlicerCommand.Execute(null);
        await Settle();
        PressPanel(SlicerPanel.Columns.Single(c => c.Name == "Bolt").Spoken);
        await Settle();
        Check(SlicerPanel.HasPivots && SlicerPanel.Pivots.Count(p => p.IsOn) == 1, "the other pivot table of the list is offered");
        var before = Seen("A15:C22");
        SlicerPanel.Pivots.Single(p => !p.IsOn).IsOn = true;
        await Settle();
        Check(SlicerPanel.Pivots.All(p => p.IsOn), "now it filters both: " + Shell.Toast);
        await PressSlice("Bolt", SlicerNamed("Bolt").Slicer!.Info.Items[0].Name);
        Check(Seen("A15:C22") != before, "one press changes both");
        await Shot("slicer-for-two");
        SavePages(new global::Matrix.Sheets.UI.Printing.SheetPages(Sheet, PageSettings.Of(Sheet), Book.PicturesOf(Sheet), "", DateTime.Now), "slicer-print");
        SlicerPanel.Pivots[0].IsOn = false;
        SlicerPanel.Pivots[1].IsOn = false;
        await Settle();
        Check(SlicerPanel.Pivots.Count(p => p.IsOn) == 1, "the last one stays");
    }

    private async Task SlicerLooks()
    {
        await NewBook();
        Fill("A1", [.. new object[][] { ["Város", "Szám"] }.Concat(Enumerable.Range(1, 40).Select(i => new object[] { "Város " + i.ToString("00", Book.Book.Culture), i }))]);
        Go("A3");
        Book.TableCommand.Execute(null);
        await Settle();
        Book.Do(() => Book.AddSlicer(Book.CurrentTable, null, "Város", false));
        await Settle();
        var (picture, _) = View.Grid.SlicerOf(SlicerNamed("Város"))!.Value;
        Check(picture.Scrolls, "forty are more than it shows");
        Check(View.Grid.TurnSlicer(SliceAt("Város", "On"), 3), "the wheel turns it");
        await PressSlice("Város", "On");
        await PressSlice("Város", "Város 14");
        Same("Város 14", Chosen("Város"), "one from further down");
        await Shot("slicer-long");
        foreach (var theme in new[] { ThemeChoice.Dark, ThemeChoice.Neon })
        {
            Appearance.ApplyTheme(theme);
            await Settle(200);
            await Shot("slicer-" + theme);
        }
        Appearance.ApplyTheme(ThemeChoice.Light);
        host.Settings.Update(s => s.TextScale = 2.5);
        await Settle(300);
        Book.SlicerCommand.Execute(null);
        await Settle(300);
        await Shot("slicer-250-panel");
        Usable("the panel at 250%");
        Book.ClosePanel();
        await Settle(300);
        await Shot("slicer-250");
        host.Settings.Update(s => s.TextScale = 1);
        await Settle(300);
    }

    private async Task SlicersOfExcel()
    {
        var source = Path.Combine(host.Paths.DataDir, "slicers-excel.xlsx");
        Check(File.Exists(source), "the sample is there");
        if (!File.Exists(source))
        {
            return;
        }
        var path = Path.Combine(OutDir, "slicers-excel.xlsx");
        File.Copy(source, path, true);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(400);
        Check(Book.Notice is null, "all of them are understood: " + Book.Notice);
        foreach (var sheet in Book.Book.Sheets.Where(s => Book.Book.Slicers.On(s).Count > 0).ToList())
        {
            Book.Show(sheet);
            await Settle();
            Check(Book.PicturesOf(sheet).Where(p => p.Kind == DrawingKind.Slicer).All(p => Book.Editor.SliceProblem(p.Slicer!.Slicer.Cache) is null), sheet.Name + ": all of them work");
            await Shot("slicer-excel-" + sheet.Name.Replace(' ', '-'));
        }
    }
}
