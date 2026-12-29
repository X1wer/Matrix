// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Slicers;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;

namespace Matrix.App;

/// <summary>The views where they are not usual: areas to be printed, frozen rows of scrolled sheets, hidden rows, small windows, pages with titles.</summary>
internal sealed partial class UiTest
{
    private async Task ViewsElsewhere()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new[] { ViewReach, ViewSizes, ViewCorners };
        for (var i = 0; i < all.Length; i++)
        {
            if (only is null || only == (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                await all[i]();
            }
        }
    }

    private bool IsActiveSeen => Grid.RectOf(Book.Place.Active.Row, Book.Place.Active.Col) is not null;

    /// <summary>Changes something in the file of the sheet that no command sets.</summary>
    private void ChangeXml(string element, Action<XElement> change)
    {
        var s = Sheet;
        var e = s.Element(element) is { } old ? new XElement(old) : new XElement(s.Xml.Name.Namespace + element);
        change(e);
        Book.Do(() => Book.Book.History.Run("undo.view", () => Book.Book.SetXml(s, element, e)));
    }

    private void Print(params string[] areas)
    {
        Go(areas[0]);
        foreach (var a in areas.Skip(1))
        {
            Book.Place.Select(Range(a), add: true);
        }
        Book.PrintAreaCommand.Execute(true);
    }

    private async Task At(string cell)
    {
        Go(cell);
        Grid.BringIntoView(Book.Place.Active.Row, Book.Place.Active.Col);
        await Settle();
    }

    private async Task Key1(Key key, ModifierKeys keys = ModifierKeys.None)
    {
        Grid.Press(key, keys);
        await Settle();
    }

    /// <summary>The active cell is that one, and it is seen.</summary>
    private void Stands(string cell, string what) => Check(Name(Book.Place.Active) == cell && IsActiveSeen, $"{what}: {Name(Book.Place.Active)}, wanted {cell}{(IsActiveSeen ? "" : ", not seen")}");

    // ---- 1: nobody gets to a cell that is not seen ----

    private async Task ViewReach()
    {
        await LongList(60, 5);
        Print("A1:C20");
        Go("B20");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        await At("B20");
        Shell.ShowToast("-");
        Type("99");
        await Settle();
        Stands("B20", "after the last printed row there is nowhere to go");
        Check(Shell.Toast == Loc.Get("View_PaperEnds"), "and that is said: " + Shell.Toast);
        Go("C5");
        Shell.ShowToast("-");
        Type("98", Key.Tab);
        await Settle();
        Check(Name(Book.Place.Active) == "C5" && Shell.Toast == Loc.Get("View_PaperEnds"), "the same after the last printed column");
        await Key1(Key.Down, ModifierKeys.Control);
        Stands("C20", "Ctrl and an arrow go to the end of the paper");
        await Key1(Key.Home, ModifierKeys.Control);
        Stands("A1", "and back to its beginning");
        Same(60, Sheet.UsedArea.Rows, "nothing has been typed anywhere else");

        // Somewhere else by its name: it is not shown there, and nothing is typed, taken away or put in where nobody sees it.
        Book.GoTo("E40");
        await Settle();
        var before = (Shown("E40"), Book.Book.History.Position);
        Shell.ShowToast("-");
        Grid.Editor.Begin("vakon", enterMode: true);
        Check(Grid.Editor.Session is null && Shell.Toast == Loc.Get("Cell_OffPaper"), "nothing can be typed into a cell that is on no paper: " + Shell.Toast);
        Shell.ShowToast("-");
        await Key1(Key.Delete);
        Check(Shell.Toast == Loc.Get("Cell_OffPaper"), "nor deleted");
        Go("A2");
        Book.CopyCommand.Execute(null);
        Book.GoTo("E40");
        Shell.ShowToast("-");
        Book.PasteCommand.Execute(null);
        await Settle();
        Check(Shell.Toast == Loc.Get("Cell_OffPaper") && (Shown("E40"), Book.Book.History.Position) == before, "nor pasted there");
        Book.ForgetCopy();
        await Key1(Key.Up);
        Check(IsActiveSeen, "an arrow leads back to the paper: " + Name(Book.Place.Active));
        var path = Path.Combine(OutDir, "view-off-paper.xlsx");
        Book.GoTo("E40");
        await File.WriteAllBytesAsync(path, Book.Write(path));
        await NewBook();
        await Shell.OpenAsync(path);
        await Until(() => Shell.Document is not null && Book.OpenedFrom == path, "opened");
        await Settle(200);
        Grid.Editor.Begin("vakon", enterMode: true);
        Check(Grid.Editor.Session is null && Book.ShownAs == ViewKind.Pages, "nor in a file that was left there");

        // Areas that do not lie below each other.
        await LongList(130, 10);
        Print("B2:C60", "E70:F75");
        Go("A1");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        Stands("B2", "from a cell that is not printed one gets to the nearest that is");
        await At("C60");
        await Key1(Key.Down);
        Stands("E70", "an arrow goes on to the next sheet of paper");
        await Key1(Key.Up);
        Stands("C60", "and back");
        await Key1(Key.PageDown);
        Stands("E70", "Page Down as well");
        await Key1(Key.PageUp);
        Check(IsActiveSeen && Book.Place.Active.Row < 60, "and Page Up: " + Name(Book.Place.Active));
        await At("E70");
        for (var i = 0; i < 40; i++)
        {
            Grid.ScrollRows(-3, 1);
        }
        await Settle();
        Same(1, Book.Place.Top, "the wheel comes from the second area back to the beginning of the first");
        await At("B30");
        await Key1(Key.Home, ModifierKeys.Control);
        Stands("B2", "Ctrl+Home goes to the first printed cell");
        await At("C60");
        Type("77");
        await Settle();
        Same("C60", Name(Book.Place.Active), "but who types is not taken away to another area");

        // Areas that lie side by side at different heights.
        await LongList(130, 8);
        Print("A1:B100", "D60:E62");
        Go("A1");
        Shell.ShowToast("-");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        Check(Book.ShownAs == ViewKind.Normal && Sheet.ViewAs == ViewKind.Normal && Shell.Toast == Loc.Get("View_Ragged"), "that cannot be laid out as paper, and it is said: " + Shell.Toast);
        ChangeXml("sheetViews", v => v.Elements().First().SetAttributeValue("view", "pageLayout"));
        await Settle(300);
        Check(Book.ShownAs == ViewKind.Normal && Sheet.ViewAs == ViewKind.Pages && Book.ViewText == Loc.Get("View_Ragged") && Book.ViewMore is null, "a file that asks for it is shown as usual, with the reason above");
        await Shot("paper-ragged");
        await At("A80");
        Type("ide");
        await Settle();
        Check(Shown("A80") == "ide" && IsActiveSeen, $"and everything can be typed into: {Shown("A80")}, {Name(Book.Place.Active)}");
        Book.LookAtCommand.Execute(ViewKind.Normal);
        await Settle();
        Check(Book.ViewText is null, "the button leads out of it");
        Print("A1:B100", "D1:E100");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        Check(Book.ShownAs == ViewKind.Pages, "areas at the same height can lie side by side");
        PapersAreRight("two areas side by side");
        Book.LookAtCommand.Execute(ViewKind.Normal);

        // Frozen in a sheet that was scrolled: what lies before it is not seen.
        await LongList(130, 14);
        void Freeze(string from, int rows, int cols, string first) => ChangeXml("sheetViews", v =>
        {
            var view = v.Elements().First();
            view.SetAttributeValue("topLeftCell", from);
            view.Elements(Sheet.Xml.Name.Namespace + "pane").Remove();
            view.AddFirst(new XElement(Sheet.Xml.Name.Namespace + "pane", cols > 0 ? new XAttribute("xSplit", cols) : null, new XAttribute("ySplit", rows), new XAttribute("topLeftCell", first), new XAttribute("activePane", cols > 0 ? "bottomRight" : "bottomLeft"), new XAttribute("state", "frozen")));
        });
        Freeze("C11", 4, 2, "E30");
        await At("F30");
        await Key1(Key.Home);
        Stands("C30", "Home goes to the first column that is seen");
        await At("F31");
        await Key1(Key.Up, ModifierKeys.Control);
        Stands("F11", "Ctrl and an arrow to the first row that is seen");
        await Key1(Key.Up);
        Stands("F11", "and an arrow no further");
        await At("F31");
        await Key1(Key.Home, ModifierKeys.Control);
        Stands("E15", "Ctrl+Home to the first cell that scrolls");
        Book.GoTo("A2");
        Shell.ShowToast("-");
        Grid.Editor.Begin("vakon", enterMode: true);
        Check(Grid.Editor.Session is null && Shell.Toast == Loc.Get("Cell_BehindFrozen"), "nothing can be typed before them: " + Shell.Toast);
        Book.Place.Select(Area.Whole, new CellPos(0, 0));
        Shell.ShowToast("-");
        Book.CopyCommand.Execute(null);
        Check(Shell.Toast != Loc.Get("Cell_BehindFrozen"), "all cells at once are another matter");
        Book.ForgetCopy();

        // A file may say that rows are frozen at the very end of the sheet.
        foreach (var (from, rows) in new[] { ("A1048576", 5), ("A1048570", 5), ("A1048570", 60) })
        {
            await LongList(30, 5);
            Freeze(from, rows, 0, "A1048576");
            await Settle(200);
            Grid.Press(Key.Down, ModifierKeys.None);
            await Settle();
            Check(IsActiveSeen && host.UnexpectedErrors == 0, $"{rows} rows frozen from {from}: the cell one gets to is seen, {Name(Book.Place.Active)}");
        }

        // F6 to a part that begins with hidden rows.
        await LongList(180, 5);
        Go("A1:A3");
        Book.HideCommand.Execute("hideRows");
        await At("B30");
        Book.CutWindowCommand.Execute("rows");
        await Settle();
        Grid.ScrollPart(true, 0, 0);
        Grid.ScrollPart(true, 1, 100);
        await Settle();
        Tap(InPart(1, 105));
        await Settle();
        View.FocusSheet();
        View.NextPart(true);
        await Settle();
        Check(!Book.Place.IsLow && IsActiveSeen && Grid.Metrics.RowHeight(Book.Place.Active.Row) > 0, "F6 goes to a cell that is not hidden: " + Name(Book.Place.Active));

        // Printed rows that are hidden, and what is undone and done again.
        await LongList(180, 6);
        Print("B10:C30");
        await At("E100");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        Stands("C30", "on paper the nearest cell that is printed");
        Shell.UndoCommand.Execute(null);
        await At("E100");
        Shell.RedoCommand.Execute(null);
        await Settle(300);
        Grid.Editor.Begin("vakon", enterMode: true);
        Check(Grid.Editor.Session is null, "done again nothing is typed where nobody sees it");
        Go("B10:C12");
        Book.HideCommand.Execute("hideRows");
        Book.LookAtCommand.Execute(ViewKind.Normal);
        await At("B2");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(500);
        Stands("B13", "with the first printed rows hidden the one after them");
    }

    // ---- 2: what is seen where, with titles, in the middle of the paper, in small windows ----

    private async Task ViewSizes()
    {
        // Titles that take more than there is room for.
        await LongList(180, 6);
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { TitleRows = (0, 4) });
        Book.LookAtCommand.Execute(ViewKind.Pages);
        (_window.Width, _window.Height) = (700, 420);
        await Settle(300);
        foreach (var zoom in new[] { 0.5, 1.0, 1.5, 2.5 })
        {
            Book.Zoom = zoom;
            await Settle(200);
            var first = Book.EdgesOf(Sheet).Pages!.Select(p => p.Row1).Where(r => r > 0).Min();
            foreach (var row in new[] { first, first + 1, first - 1 })
            {
                await At("B" + (row + 1));
                Check(IsActiveSeen, $"in a window {Grid.ActualHeight:0} high, at {zoom:P0} with five title rows, row {row + 1} is seen");
            }
        }
        await Shot("paper-titles-small");
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(250);

        // Page Down leaves nothing out.
        await LongList(180, 5);
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { TitleRows = (0, 7) });
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        Book.Zoom = 1;
        Go("A41");
        Grid.ScrollTo(40, 0);
        await Settle(200);
        var seen = new HashSet<int>();
        for (var i = 0; i < 14; i++)
        {
            await Settle();
            seen.UnionWith(Enumerable.Range(40, 138).Where(r => Grid.PlacesOf(r, 0).Count > 0));
            Grid.Press(Key.PageDown, ModifierKeys.None);
        }
        Check(Enumerable.Range(40, seen.Max() - 39).All(seen.Contains) && seen.Max() > 170, $"with titles Page Down passes over nothing: {string.Join(",", Enumerable.Range(40, seen.Max() - 39).Where(r => !seen.Contains(r)).Select(r => r + 1))} up to {seen.Max() + 1}");
        Grid.ScrollTo(80, 0);
        await Settle();
        PapersAreRight("with eight title rows");

        // A shape over the end of a page: on both it lies over the same cells.
        foreach (var titles in new[] { false, true })
        {
            await LongList(180, 6);
            Go("B45:D56");
            Book.AddShape("rect", "Alakzat", new Matrix.Sheets.Shapes.ShapeDress());
            await Settle();
            Book.ClosePanel();
            Book.ChoosePicture(null);
            Book.PlacePicture(Book.PicturesOf(Sheet)[0], new Rect(80, 44 * 20, 200, 12 * 20), true);
            Book.ChoosePicture(null);
            Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { TitleRows = titles ? (0, 1) : null });
            Book.LookAtCommand.Execute(ViewKind.Pages);
            Book.Zoom = 0.7;
            await Settle(500);
            Grid.ScrollTo(38, 0);
            await Settle(300);
            var drawing = Book.PicturesOf(Sheet)[0].Drawing;
            var (shapes, last) = (Grid.PlacesOf(Book.PicturesOf(Sheet)[0]), Grid.PlacesOf(drawing.To!.Value.Row, 1));
            var (topRow, bottomRow) = (Grid.PlacesOf(drawing.From.Row, 1)[0], last[0]);
            Check(shapes.Count == 2 && Math.Abs(shapes[0].Top - topRow.Top) < topRow.Height && shapes[1].Bottom > bottomRow.Top - 1.5 && shapes[1].Bottom < bottomRow.Bottom + 1.5,
                $"a shape over the end of a page{(titles ? " with titles" : "")}: {string.Join(" and ", shapes.Select(r => $"{r.Top:0}-{r.Bottom:0}"))}; its rows {topRow.Top:0} to {bottomRow.Bottom:0}");
        }

        // Printed in the middle of the paper, with large or no margins.
        foreach (var (what, page) in new (string, Func<PageSettings, PageSettings>)[] { ("usual", p => p), ("centred down", p => p with { CenterDown = true }), ("centred across", p => p with { Center = true }), ("top 2, bottom 0", p => p with { Top = 2, Bottom = 0 }) })
        {
            await LongList(56, 10);
            Book.Editor.SetPage(Sheet, page(PageSettings.Of(Sheet)));
            Book.LookAtCommand.Execute(ViewKind.Pages);
            Book.Zoom = what.Contains("across", StringComparison.Ordinal) ? 1.5 : 1;
            await Settle(500);
            var (row, col) = (Book.EdgesOf(Sheet).Pages!.Select(p => p.Row1).Where(r => r > 0).Min(), Book.EdgesOf(Sheet).Pages!.Select(p => p.Col1).Where(c => c > 0).Min());
            await At("B" + row);
            var steps = new List<bool>();
            for (var i = 0; i < 3; i++)
            {
                await Key1(Key.Down);
                steps.Add(IsActiveSeen);
            }
            Book.Place.Go(1, col - 1);
            Grid.BringIntoView(1, col - 1);
            await Settle();
            for (var i = 0; i < 2; i++)
            {
                await Key1(Key.Right);
                steps.Add(IsActiveSeen);
            }
            Check(steps.TrueForAll(s => s), $"{what}: over the end of a page every cell is seen: {string.Join(' ', steps)}");
            PapersAreRight(what);
        }

        // The header, the numbers of the pages, printed row numbers and column letters.
        await LongList(60, 5);
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { Header = "&C&F", Footer = "&C&P / &N", FirstNumber = 7, Headings = true });
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        await Shot("paper-headings");
        PapersAreRight("with row numbers and column letters printed");
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { Center = true, CenterDown = true, TitleRows = (0, 1), TitleCols = (0, 0), Scale = 70 });
        await Settle(500);
        PapersAreRight("the same smaller, in the middle, with titles");
        await Shot("paper-headings-centred");
        Same(Book.SuggestedName, Book.EdgesOf(Sheet).Source!.FileName, "the header names the file");
        var path = Path.Combine(OutDir, "view-named.xlsx");
        _picker.Answers.Enqueue(path);
        Check(await Shell.SaveAsAsync(), "saved under a name");
        await Settle(300);
        Same(path, Book.EdgesOf(Sheet).Source!.FileName, "and says the new name at once");

        // The height of a row pulled with the mouse, on paper: its lines there are a little higher than on the screen.
        await LongList(60, 5);
        Book.SetHeight((4, 4), 90);
        Book.LookAtCommand.Execute(ViewKind.Pages);
        Book.Zoom = 1;
        await Settle(500);
        var r = Grid.RectOf(4, 0)!.Value;
        Grid.Press(new Point(10, r.Bottom - 1), false, 1, ModifierKeys.None);
        Grid.Move(new Point(10, r.Bottom + 2));
        Grid.Release(new Point(10, r.Bottom + 2));
        await Settle(300);
        Check(Sheet.Cells.Props(4).Height is > 90.5 and < 93.5, $"three dots lower a row of 90 points becomes a little higher: {Sheet.Cells.Props(4).Height}");

        // A file that hides every row it does not name: a million of them must not be gone through again and again.
        await LongList(120, 6);
        ChangeXml("sheetFormatPr", f => f.SetAttributeValue("zeroHeight", 1));
        Go("A1");
        await Settle(200);
        async Task Quick(string what)
        {
            var all = new List<long>();
            for (var i = 0; i < 3; i++)
            {
                var w = Stopwatch.StartNew();
                Grid.LeaveNowhere();
                all.Add(w.ElapsedMilliseconds);
                await Settle(10);
            }
            Check(all.Min() < 25, $"laid out quickly at the end of what is not hidden, {what}: {string.Join(' ', all)} ms");
        }
        Grid.ScrollTo(110, 0);
        await Quick("usual");
        Book.CutWindowCommand.Execute("rows");
        await Settle(200);
        Grid.ScrollPart(true, 0, 110);
        Grid.ScrollPart(true, 1, 110);
        await Quick("cut in two");
        Book.CutWindowCommand.Execute("none");
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { TitleRows = (0, 2) });
        var watch = Stopwatch.StartNew();
        Book.LookAtCommand.Execute(ViewKind.Pages);
        Grid.ScrollTo(100, 0);
        await Settle(50);
        Check(watch.ElapsedMilliseconds < 1500, $"as paper: {watch.ElapsedMilliseconds} ms");
        await Quick("as paper");
        PapersAreRight("where all other rows are hidden");
        await At("B120");
        await Key1(Key.Down);
        Stands("B120", "after the last row that is not hidden there is none");
        for (var i = 0; i < 5; i++)
        {
            Grid.ScrollRows(3, 1);
        }
        await Settle();
        Check(Book.Place.Top <= 119, "and the wheel ends there");
    }

    // ---- 3: the other corners ----

    private async Task ViewCorners()
    {
        // The panel for page breaks does not carry anybody away.
        await LongList(400, 5);
        Book.BreaksCommand.Execute(null);
        await Settle(300);
        Book.AddSheetCommand.Execute(null);
        await Settle(200);
        Book.Show(Book.Book.Sheets[0]);
        await Settle(200);
        await At("B300");
        var top = Book.Place.Top;
        Book.NextSheet(1);
        await Settle(200);
        Book.NextSheet(-1);
        await Settle(300);
        Same(top, Book.Place.Top, "to another sheet and back, the sheet stays where it was");
        var panel = Book.Panel as BreaksPanel;
        Check(panel is not null, "the panel is still open");
        panel!.Chosen = panel.Items[0];
        await Settle();
        Check(Grid.PlacesOf(panel.Items[0].Line, 0).Count > 0, "what is chosen in the list is shown");
        await At("B300");
        top = Book.Place.Top;
        Book.SetHeight((9, 9), 60);
        await Settle(600);
        Same(top, Book.Place.Top, "and when something changes further up");
        Check(Grid.Editor.Begin("a következő", enterMode: true), "something is being typed");
        await Settle(600);
        Same(top, Book.Place.Top, "nor while somebody types");
        Grid.Editor.Cancel();
        Check(panel.Chosen == panel.Items[0], "although another one is chosen in the list");
        Book.ClosePanel();
        await At("B200");
        Book.BreaksCommand.Execute(null);
        await Settle(300);
        Check(IsActiveSeen && Book.Panel is BreaksPanel { Chosen: { Rows: true, Line: var near } } && Math.Abs(near - 199) < 40, "opened, it begins with the break nearest to where one is");
        Book.ClosePanel();

        // A sheet that is too long for pages.
        await LongList(61_000, 2);
        ChangeXml("sheetViews", v => v.Elements().First().SetAttributeValue("view", "pageBreakPreview"));
        await Settle(200);
        var position = Book.Book.History.Position;
        Shell.ShowToast("-");
        Book.BreaksCommand.Execute(null);
        await Settle(200);
        Check(Book.Panel is not BreaksPanel && Book.Book.History.Position == position && Sheet.ViewAs == ViewKind.Breaks && Shell.Toast == Loc.F("View_TooLong", 60_000), "the panel is refused for it, nothing changes: " + Shell.Toast);

        // What is frozen comes back, also after the way back was undone.
        await LongList(60, 5);
        Book.FreezeCommand.Execute("row");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        Book.LookAtCommand.Execute(ViewKind.Normal);
        Same(1, Sheet.FrozenRows, "back from paper the header is frozen again");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Book.LookAtCommand.Execute(ViewKind.Normal);
        await Settle();
        Check(Sheet is { FrozenRows: 1, ViewAs: ViewKind.Normal }, "undone and gone back once more, it still is");
        Book.FreezeCommand.Execute("none");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        Book.LookAtCommand.Execute(ViewKind.Normal);
        Same(0, Sheet.FrozenRows, "but not when it was not frozen before");

        // A break at a row that is hidden.
        await LongList(180, 5);
        Go("A31");
        Book.BreakCommand.Execute("row");
        Go("A29:A33");
        Book.HideCommand.Execute("hideRows");
        Go("A1");
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        Book.Zoom = 1;
        await Settle(500);
        Grid.ScrollTo(20, 0);
        await Settle(200);
        var next = Grid.PlacesOf(33, 0)[0];
        var to = Grid.PlacesOf(24, 0)[0];
        Grid.Press(new Point(next.X + 12, next.Y + 1), false, 1, ModifierKeys.None);
        Grid.Move(new Point(next.X + 12, to.Y + 20));
        Grid.Move(new Point(next.X + 12, to.Y + 1));
        Grid.Release(new Point(next.X + 12, to.Y + 1));
        await Settle();
        Same("25|", BreaksNow, "a break that lies among hidden rows can be dragged");

        // Two areas side by side: what counts is the page of the area where the break is.
        await LongList(130, 8);
        Print("A1:B120", "D41:E46");
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        await Settle(300);
        var first = Book.EdgesOf(Sheet).MovableRows.Min();
        Same(first + 10, Book.MoveBreak(true, first, first + 10), "a break in one of two areas");
        Check(PageSettings.Of(Sheet).Scale < 90 && Printed.Any(p => p is { Row1: 0, Col1: 0 } && p.Row2 == first + 9), $"the whole page of its area becomes smaller: {PageSettings.Of(Sheet).Scale}%, {string.Join(' ', Printed.Select(p => $"{p.Row1 + 1}-{p.Row2 + 1}"))}");

        // The cut stays between the same rows in every view, and in the file.
        await LongList(300, 6);
        Book.CutWindowCommand.Execute("rows");
        Book.PutCut(true, 200);
        await Settle();
        foreach (var kind in new[] { ViewKind.Breaks, ViewKind.Pages, ViewKind.Normal, ViewKind.Pages, ViewKind.Breaks })
        {
            Book.LookAtCommand.Execute(kind);
            await Settle(200);
            Check(Sheet.Cut is { Down: > 198 and < 202 }, $"cut at 200, and in the view {kind} at {Sheet.Cut?.Down:0.0}");
        }
        var path = Path.Combine(OutDir, "view-cut.xlsx");
        await File.WriteAllBytesAsync(path, Book.Write(path));
        await NewBook();
        await Shell.OpenAsync(path);
        await Until(() => Shell.Document is not null && Book.OpenedFrom == path, "opened");
        await Settle(200);
        Book.LookAtCommand.Execute(ViewKind.Normal);
        await Settle(200);
        Check(Sheet.Cut is { Down: > 197 and < 203 }, $"opened again, in the usual view as well: {Sheet.Cut?.Down:0.0}");

        // The window becomes too small for two parts, and large again.
        await LongList(300, 6);
        Go("B5");
        Book.CutWindowCommand.Execute("rows");
        await Settle();
        Grid.ScrollPart(true, 1, 200);
        await Settle();
        Tap(InPart(0, 6));
        await Settle();
        (_window.Width, _window.Height) = (560, 420);
        await Settle(300);
        for (var i = 0; i < 3; i++)
        {
            await Key1(Key.PageDown);
            Check(IsActiveSeen, $"in a small window the active cell is seen: {Name(Book.Place.Active)}, parts {Grid.IsCut(true)}");
        }
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(300);
        Check(IsActiveSeen && Grid.IsCut(true), "and in the large one again: " + Name(Book.Place.Active));

        // A slicer that lies over the end of a page is pressed where it is seen.
        await NewBook();
        Fill("A1", Costs);
        Go("B4");
        Book.TableCommand.Execute(null);
        await Settle();
        Book.SlicerCommand.Execute(null);
        await Settle();
        PressPanel(SlicerPanel.Columns.Single(c => c.Name == "Kategória").Spoken);
        await Settle();
        Book.ClosePanel();
        var info = SlicerNamed("Kategória");
        var size = Grid.Room.RectOf(info.Drawing).Size;
        Book.PlacePicture(info, new Rect(60, 47 * 20, size.Width, size.Height), false);
        Book.ChoosePicture(null);
        Book.LookAtCommand.Execute(ViewKind.Pages);
        Book.Zoom = 0.7;
        await Settle(500);
        Grid.ScrollTo(35, 0);
        await Settle(300);
        info = SlicerNamed("Kategória");
        var places = Grid.PlacesOf(info);
        var pressed = 0;
        foreach (var (index, name, x, y) in Grid.SlicerOf(info)!.Value.Picture.Boxes.Where(b => b.Part == SlicePart.Item).Select(b => (b.Index, SlicerInfo.NameOf(info.Slicer!.Info.Items[b.Index]), b.X + (b.Width / 2), b.Y + (b.Height / 2))).ToList())
        {
            var at = new Point(places[^1].X + (x * Grid.CellZoom), places[^1].Y + (y * Grid.CellZoom));
            if (Grid.CellAt(at) is not { Row: >= 49 })
            {
                continue;
            }
            Tap(at);
            await Settle(300);
            pressed++;
            Check(Chosen("Kategória").Contains(name, StringComparison.Ordinal) && Book.ChosenPicture is null, $"{name} is pressed on the second page: {Chosen("Kategória")}");
            // The rows that are filtered out have moved it.
            Book.ClearSlicer(SlicerNamed("Kategória").Slicer!);
            await Settle(300);
            await Until(() => Grid.PlacesOf(SlicerNamed("Kategória")) is var now && now.Count == places.Count && Math.Abs(now[^1].Y - places[^1].Y) < 1, "it is back in its place");
        }
        Check(places.Count == 2 && pressed > 0, $"the slicer is seen on {places.Count} pages, {pressed} items on the second");
    }
}
