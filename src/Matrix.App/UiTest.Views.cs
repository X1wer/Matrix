// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;

namespace Matrix.App;

/// <summary>The window cut in two, the breaks between pages on the sheet, sheets of paper, the whole screen.</summary>
internal sealed partial class UiTest
{
    private async Task Views()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new[] { ViewCut, ViewCutWork, ViewBreaks, ViewBreaksWork, ViewPaper, ViewPaperWork, ViewFull, ViewFiles, ViewLooks };
        for (var i = 0; i < all.Length; i++)
        {
            if (only is null || only == (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                await all[i]();
            }
        }
    }

    private SheetGrid Grid => View.Grid;

    /// <summary>A list that takes several pages, with a header.</summary>
    private async Task LongList(int rows = 180, int cols = 14)
    {
        await NewBook();
        var book = Book.Book;
        Book.Do(() => book.History.Run("undo.type", () =>
        {
            for (var c = 0; c < cols; c++)
            {
                book.Put(Sheet, 0, c, new Cell("Oszlop " + (c + 1), null, 0));
                for (var r = 1; r < rows; r++)
                {
                    book.Put(Sheet, r, c, new Cell((r * 100.0) + c, null, 0));
                }
            }
        }));
        Go("A1");
        await Settle(150);
    }

    private static string Name(CellPos at) => at.ToString();

    private int First(int part) => Book.Place.First(true, part) + 1;

    private Point MiddleOf(Rect r) => new(r.X + Math.Min(r.Width / 2, 20), r.Y + (r.Height / 2));

    /// <summary>Where a row is seen in one of the parts.</summary>
    private Point InPart(int part, int row, int col = 1)
    {
        var (from, to) = Grid.PlaceOf(true, part);
        for (var y = from + 2; y < to; y += 2)
        {
            if (Grid.CellAt(new Point(Grid.PlaceOf(false, 1).From + 4, y)) is { } at && at.Row == row)
            {
                for (var x = Grid.PlaceOf(false, 1).From + 4; x < Grid.ActualWidth; x += 4)
                {
                    if (Grid.CellAt(new Point(x, y)) is { } there && there.Col == col)
                    {
                        return new Point(x + 14, y + 4);
                    }
                }
            }
        }
        throw new InvalidOperationException($"row {row + 1} is not seen in part {part}");
    }

    private void Tap(Point p, ModifierKeys keys = ModifierKeys.None, int clicks = 1)
    {
        Grid.Press(p, false, clicks, keys);
        Grid.Release(p);
    }

    // ---- 1: two parts ----

    private async Task ViewCut()
    {
        await LongList();
        Go("B5");
        var steps = Book.Book.History.Position;
        Book.CutWindowCommand.Execute("rows");
        await Settle();
        Check(Book.IsWindowCut && Grid.IsCut(true) && !Grid.IsCut(false), "the window has two parts, one below the other");
        Check(Book.Book.History.Position != steps && Book.Book.History.UndoName == "undo.cutWindow", "it is one step");
        Same(1, First(0), "the upper part begins where the window did");
        Check(First(1) > 8 && First(1) <= Grid.PageOf(true, 0) + 2, $"the lower one goes on where the upper one ends: {First(1)} after {Grid.PageOf(true, 0)} rows");
        Check(!Book.Place.IsLow, "the keyboard is in the part where the active cell was");
        await Shot("cut");

        Grid.ScrollPart(true, 1, 150);
        await Settle();
        Same((1, 151), (First(0), First(1)), "the lower part scrolls on its own");
        Down(DownBar, 60);
        await Settle();
        Same((1, 61), (First(0), First(1)), "with its scroll bar");
        Down(UpperBar, 20);
        await Settle();
        Same((21, 61), (First(0), First(1)), "and the upper part with another one");
        Grid.ScrollRows(3, 0);
        Grid.ScrollRows(-6, 1);
        await Settle();
        Same((24, 55), (First(0), First(1)), "the wheel turns the part under the mouse");
        await Shot("cut-scrolled");

        // Clicking takes the keyboard there, and nothing scrolls.
        Tap(InPart(1, 60));
        await Settle();
        Same(("B61", true, 24, 55), (Name(Book.Place.Active), Book.Place.IsLow, First(0), First(1)), "a click selects in the lower part");
        for (var i = 0; i < 20; i++)
        {
            Grid.Press(Key.Down, ModifierKeys.None);
        }
        await Settle();
        Check(Name(Book.Place.Active) == "B81" && First(0) == 24 && First(1) > 55, $"the arrows scroll only that part: {First(0)}, {First(1)}");
        Tap(InPart(0, 27));
        Grid.Press(Key.PageDown, ModifierKeys.None);
        await Settle();
        Check(First(0) > 24 && !Book.Place.IsLow, "Page Down turns the pages of the upper part");
        Grid.Press(Key.Home, ModifierKeys.Control);
        await Settle();
        Same(("A1", 1), (Name(Book.Place.Active), First(0)), "Ctrl+Home leads to the beginning, in the upper part");
        var low = First(1);

        // What is typed in one part is seen in the other at once.
        Grid.ScrollPart(true, 1, 0);
        await Settle();
        Go("A3");
        Type("7777");
        await Settle();
        Same("7777", Shown("A3"), "typed in the upper part");
        Check(Grid.PlacesOf(2, 0).Count == 2, "the same cell is seen twice");
        Grid.ScrollPart(true, 1, low - 1);

        // Selecting from one part to the other: the beginning and the end of a long list without scrolling.
        Tap(InPart(0, 4, 3));
        await Settle();
        var end = InPart(1, low + 2);
        Grid.Press(InPart(0, 1), false, 1, ModifierKeys.None);
        Grid.Move(end);
        Grid.Release(end);
        await Settle();
        Same($"B2:B{low + 3}", A1.Range(Book.Place.Area), "dragging from the upper part into the lower one selects everything between");
        Tap(InPart(0, 1));
        Tap(InPart(1, low + 3), ModifierKeys.Shift);
        Same($"B2:B{low + 4}", A1.Range(Book.Place.Area), "Shift and a click do the same");

        // The bar itself.
        var bar = Grid.CutBarFor(true)!;
        var at = Grid.CutBarOf(true)!.Value;
        Check(at.Height >= 30 && bar.Buttons.All(b => b.ActualHeight >= 28 && b.ActualWidth >= 30), $"the bar and its buttons are large enough to be hit: {at.Height:0}");
        steps = Book.Book.History.Position;
        Grid.BeginCutDrag(true, at.Top + 10);
        Grid.DragCut(at.Top + 100);
        await Settle();
        var there = Grid.CutBarOf(true)!.Value.Top;
        Check(there > at.Top + 60 && Book.Book.History.Position == steps, "it follows the mouse at once, and is no step yet");
        Grid.EndCutDrag(true);
        await Settle();
        Check(Math.Abs(Grid.CutBarOf(true)!.Value.Top - there) < 1 && Book.Book.History.Position != steps, "let go, it stays there");
        var rows = Grid.PageOf(true, 0);
        Check(Math.Abs(Grid.StripEnd(true, 0) - there) < 1.5, "at the end of a whole row");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Math.Abs(Grid.CutBarOf(true)!.Value.Top - at.Top) < 1, "undone in one step");
        Grid.BeginCutDrag(true, at.Top + 10);
        Grid.DragCut(at.Top + 100);
        await Settle();
        Check(Grid.Press(Key.Escape, ModifierKeys.None), "Esc in the middle of it");
        await Settle();
        Check(Math.Abs(Grid.CutBarOf(true)!.Value.Top - at.Top) < 1, "leaves it where it was");
        Press(bar.Buttons.First(b => NameOf(b) == Loc.Get("Cut_Down")));
        await Settle();
        Check(Grid.CutBarOf(true)!.Value.Top > at.Top + 30, "a button moves it down");
        Press(bar.Buttons.First(b => NameOf(b) == Loc.Get("Cut_Up")));
        await Settle();
        Check(Math.Abs(Grid.CutBarOf(true)!.Value.Top - at.Top) < 1, "and up again");
        for (var i = 0; i < 40; i++)
        {
            Book.MoveCut(true, -3);
        }
        await Settle();
        Check(Grid.PlaceOf(true, 0) is var (f, t) && t - f >= 40, "a part never gets so small that nothing is seen of it");
        for (var i = 0; i < 60; i++)
        {
            Book.MoveCut(true, 3);
        }
        await Settle();
        Check(Grid.PlaceOf(true, 1) is var (f2, t2) && t2 - f2 >= 40, "neither does the other one");
        await Shot("cut-low");

        // F6 goes from part to part, and never scrolls them.
        Book.PutCut(true, 200);
        await Settle();
        Grid.ScrollPart(true, 0, 0);
        Grid.ScrollPart(true, 1, 100);
        Tap(InPart(0, 2));
        View.FocusSheet();
        View.NextPart(false);
        await Settle();
        Check(Book.Place.IsLow && Name(Book.Place.Active) == "A101" && First(0) == 1 && First(1) == 101, $"F6 goes to the lower part: {Name(Book.Place.Active)}");
        Same("Alsó rész", Grid.LastTold, "and a screen reader is told which part it is");
        View.NextPart(true);
        await Settle();
        Check(!Book.Place.IsLow && Name(Book.Place.Active) == "B3", "and back to where one was: " + Name(Book.Place.Active));
        View.NextPart(false);
        View.NextPart(false);
        await Settle();
        Check(bar.Walk.HasKeyboard, "then to the buttons on the bar");
        Check(Focused is Button { IsVisible: true } first && NameOf(first) == Loc.Get("Cut_NoneHint"), "the first one makes the window one again: " + (Focused is Control d ? NameOf(d) : "nothing"));
        Press((Button)Focused!);
        await Settle();
        Check(!Book.IsWindowCut && !bar.IsVisible && Grid.IsFocused, "the window is one again, and the keyboard is in the sheet");
        Same(101, First(1), "it goes on where the user was, in the lower part");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Book.IsWindowCut, "undone: two parts");
        Shell.RedoCommand.Execute(null);
        await Settle();
        Check(!Book.IsWindowCut, "and one again");
    }

    private ScrollBar DownBar => (ScrollBar)View.FindName("Down");

    private ScrollBar UpperBar => (ScrollBar)View.FindName("DownFirst");

    /// <summary>As the mouse does it on a scroll bar.</summary>
    private static void Down(ScrollBar bar, double to)
    {
        bar.Value = to;
        bar.RaiseEvent(new ScrollEventArgs(ScrollEventType.ThumbTrack, to) { RoutedEvent = ScrollBar.ScrollEvent });
    }

    private static void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));

    // ---- 2: what else there is on a sheet that is cut ----

    private async Task ViewCutWork()
    {
        await LongList(120, 30);
        Book.CutWindowCommand.Execute("both");
        await Settle();
        Check(Grid.IsCut(true) && Grid.IsCut(false) && Grid.Parts.Count == 4, "four parts");
        Grid.ScrollPart(true, 1, 80);
        Grid.ScrollPart(false, 1, 20);
        await Settle();
        await Shot("cut-four");
        Same(4, Grid.PlacesSeen, "each shows cells");
        var bar = Grid.CutBarFor(false)!;
        Press(bar.Buttons.First(b => NameOf(b) == Loc.Get("Cut_NoneHint")));
        await Settle();
        Check(Grid.IsCut(true) && !Grid.IsCut(false), "the cross on one bar takes away that one only");
        Shell.UndoCommand.Execute(null);
        await Settle();
        foreach (var by in new[] { "left", "right", "up", "down" })
        {
            var before = (Grid.CutBarOf(true)!.Value.Top, Grid.CutBarOf(false)!.Value.Left);
            Book.CutWindowCommand.Execute(by);
            await Settle(40);
            var now = (Grid.CutBarOf(true)!.Value.Top, Grid.CutBarOf(false)!.Value.Left);
            Check(by is "left" ? now.Left < before.Left && now.Top == before.Top : by is "right" ? now.Left > before.Left : by is "up" ? now.Top < before.Top : now.Top > before.Top, $"the menu moves the cut: {by}");
        }

        // A header that was frozen, and one that is.
        Book.CutWindowCommand.Execute("none");
        Book.FreezeCommand.Execute("row");
        await Settle();
        Check(Sheet.FrozenRows == 1 && Grid.LeastOf(true) == 1, "the first row is frozen");
        Book.CutWindowCommand.Execute("rows");
        await Settle();
        Check(Sheet.FrozenRows == 0 && Grid.IsCut(true) && Shell.Toast == Loc.Get("Cut_Unfrozen"), "a cut takes its place, and that is said");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Sheet.FrozenRows == 1 && !Grid.IsCut(true), "undone: the row is frozen again");
        Shell.RedoCommand.Execute(null);
        Book.FreezeCommand.Execute("row");
        await Settle();
        Check(Sheet is { FrozenRows: 1, Cut: null } && !Grid.IsCut(true), "and the other way round");
        Book.FreezeCommand.Execute("none");

        // Filter buttons, notes, pictures: they work in every part that shows them.
        Go("A1");
        Book.ToggleFilterCommand.Execute(null);
        Book.CutWindowCommand.Execute("rows");
        await Settle();
        Grid.ScrollPart(true, 1, 0);
        await Settle();
        foreach (var part in new[] { 0, 1 })
        {
            Book.ClosePanel();
            Tap(Grid.FilterButtonAt(part, 0, 2)!.Value);
            await Settle();
            Check(Book.Panel is FilterPanel && Name(Book.Place.Active) == "C1" && Book.Place.IsLow == (part == 1), $"the filter button of part {part}");
        }
        Book.ClosePanel();
        Go("B4");
        Grid.EnterPart(false, true);
        Book.Editor.SetNote(Sheet, new CellPos(3, 1), "valami");
        Book.AddShape("rect", "", new ShapeDress());
        await Settle();
        Book.ClosePanel();
        Check(Book.PicturesOf(Sheet).Count == 1, "a shape on the sheet");
        var shape = Book.PicturesOf(Sheet)[0];
        Grid.ScrollPart(true, 0, 0);
        Grid.ScrollPart(true, 1, 0);
        await Settle();
        await Shot("cut-things");
        Same(2, Grid.PlacesOf(shape).Count, "it is seen in both parts");
        // Dragged from the lower part to the upper one it lands on the cells that are seen there.
        Grid.ScrollPart(true, 0, 60);
        await Settle();
        var from = Grid.PlacesOf(shape)[^1];
        var grab = new Point(from.X + (from.Width / 2), from.Y + 6);
        Grid.EnterPart(true, true);
        Grid.Press(grab, false, 1, ModifierKeys.None);
        var to = new Point(grab.X, Grid.PlaceOf(true, 0).From + 30);
        Grid.Move(to);
        Grid.Release(to);
        await Settle();
        var row = Book.PicturesOf(Sheet)[0].Drawing.From.Row;
        Check(row is >= 60 and <= 63, $"a drawing that is dragged into the other part gets to the rows seen there: {row + 1}");
        Book.ChoosePicture(null);

        // Several sheets together: a cut is not for all of them, so it is not made.
        Book.CutWindowCommand.Execute("none");
        Book.AddSheetCommand.Execute(null);
        Book.NextSheet(-1);
        await Settle();
        Book.ToggleTogether(Book.Book.Sheets[1]);
        await Settle();
        Check(Book.IsTogether, "two sheets together");
        var steps = Book.Book.History.Position;
        Book.CutWindowCommand.Execute("rows");
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle();
        Check(!Book.IsWindowCut && Sheet.ViewAs == ViewKind.Normal && Book.Book.History.Position == steps, "as long as sheets are together their windows stay as they are");
        Book.Leave();

        // A cell that is typed into while the other part shows something else.
        Book.CutWindowCommand.Execute("rows");
        await Settle();
        Grid.ScrollPart(true, 0, 0);
        Grid.ScrollPart(true, 1, 50);
        await Settle();
        Tap(InPart(1, 55));
        Grid.Editor.Begin("=", enterMode: true);
        await Settle();
        Grid.Press(InPart(0, 3), false, 1, ModifierKeys.None);
        Grid.Release(InPart(0, 3));
        await Settle();
        Same("=B4", Grid.Editor.Text, "a formula in the lower part points at a cell that is seen in the upper one");
        Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Same(Shown("B4"), Shown("B56"), "and reads it");
        Same((1, 51), (First(0), First(1)), "nothing has scrolled");

        // In a window that is too small for two parts there is one, and the way back is in the menu.
        (_window.Width, _window.Height) = (700, 420);
        await Settle(250);
        await Shot("cut-small");
        Check(Grid.ActualHeight > 30, $"the sheet is seen in a small window: {Grid.ActualHeight:0}");
        Book.CutWindowCommand.Execute("none");
        await Settle();
        if (!Grid.HasRoomForCut(true))
        {
            Book.CutWindowCommand.Execute("rows");
            Check(Shell.Toast == Loc.Get("Cut_NoRoom") && !Book.IsWindowCut, "without room for two parts that is said");
        }
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(250);
    }

    // ---- 3: breaks between pages ----

    private string BreaksNow => $"{string.Join(",", PageBreaks.Of(Sheet).Rows.Select(r => r + 1))}|{string.Join(",", PageBreaks.Of(Sheet).Cols.Select(A1.Col))}";

    /// <summary>The pages as they are printed, by the program's own printing.</summary>
    private IReadOnlyList<PageCells> Printed => new SheetPages(Sheet, PageSettings.Of(Sheet), Book.PicturesOf(Sheet), "", DateTime.Now).Pages;

    private async Task ViewBreaks()
    {
        await LongList();
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        await Settle();
        Check(Book.ShownAs == ViewKind.Breaks && Book.ShowsBreaks && ((FrameworkElement)View.FindName("ViewBar")).IsVisible, "the breaks are shown, and a bar says so");
        Check(Book.Zoom is >= 0.5 and <= 1, $"as large as before, or as the paper fits: {Book.Zoom}");
        var edges = Book.EdgesOf(Sheet);
        Check(edges.Pages!.SequenceEqual(Printed), "the pages are those that are printed");
        Same("51,101,151|J", $"{string.Join(",", edges.MovableRows.Order().Select(r => r + 1))}|{string.Join(",", edges.MovableCols.Order().Select(A1.Col))}", "a page of Calibri 11 has 50 rows");
        await Shot("breaks");

        // With the mouse.
        Book.Zoom = 0.6;
        await Settle();
        Grid.ScrollTo(20, 0);
        await Settle();
        var at = Grid.PlaceOfBreak(true, 50)!.Value;
        Grid.Press(at, false, 1, ModifierKeys.None);
        var to = Grid.PlaceOfBreak(true, 40)!.Value;
        Grid.Move(new Point(at.X, at.Y - 10));
        Grid.Move(to);
        await Settle();
        await Shot("breaks-dragged");
        Same("", BreaksNow.Trim('|'), "nothing has changed while it is dragged");
        Grid.Press(Key.Escape, ModifierKeys.None);
        Grid.Release(to);
        await Settle();
        Same("|", BreaksNow, "Esc leaves the page as it was");
        Drag(true, 50, 40);
        await Settle();
        Same("41|", BreaksNow, "the page ends where the line was let go");
        Check(Printed.Select(p => p.Row1 + 1).Distinct().Order().SequenceEqual([1, 41, 91, 141]) && Book.EdgesOf(Sheet).Pages!.SequenceEqual(Printed), "it is printed that way: " + string.Join(",", Printed.Select(p => p.Row1 + 1).Distinct()));
        Same("undo.moveBreak", Book.Book.History.UndoName, "one step");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("|", BreaksNow, "undone in one");
        Check(Book.EdgesOf(Sheet).Pages!.SequenceEqual(Printed), "the lines go back at once");
        Shell.RedoCommand.Execute(null);
        await Settle();

        // Further down than there is room: everything is printed smaller, as in Excel, and that is said.
        Grid.ScrollTo(36, 0);
        await Settle();
        Drag(true, 40, 60);
        await Settle();
        var page = PageSettings.Of(Sheet);
        Check(BreaksNow == "61|" && page.Scale is >= 78 and < 90 && Shell.Toast == Loc.F("Break_Smaller", page.Scale), $"more on a page makes everything smaller: {page.Scale}%");
        Check(Printed[0].Row2 == 59 && Book.EdgesOf(Sheet).Pages!.SequenceEqual(Printed), "and all of it is on that page: " + (Printed[0].Row2 + 1));
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(PageSettings.Of(Sheet).Scale == 100 && BreaksNow == "41|", "size and break come back in one step");

        // Columns.
        Drag(false, 9, 6);
        await Settle();
        Same("41|G", BreaksNow, "between columns as well");
        Drag(false, 6, 8);
        await Settle();
        Same(("41|I", 100), (BreaksNow, PageSettings.Of(Sheet).Scale), "to the right as long as there is room");
        await Shot("breaks-moved");

        // Taken away: dragged out of what is printed.
        Grid.ScrollTo(0, 0);
        await Settle();
        Drag(false, 8, 15);
        await Settle();
        Same("41|", BreaksNow, "dragged out of what is printed it is gone");
        Check(Shell.Toast == Loc.Get("Break_Gone"), "and that is said");

        // Several breaks: those that are passed over go.
        Go("A61");
        Book.BreakCommand.Execute("row");
        Go("A81");
        Book.BreakCommand.Execute("row");
        await Settle();
        Same("41,61,81|", BreaksNow, "three breaks");
        Grid.ScrollTo(38, 0);
        await Settle();
        Drag(true, 40, 70);
        await Settle();
        Same("71,81|", BreaksNow, "the one it was moved over is gone");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("41,61,81|", BreaksNow, "and comes back with one step");
        Book.LookAtCommand.Execute(ViewKind.Normal);
        await Settle();
        Check(Book.ShownAs == ViewKind.Normal && !((FrameworkElement)View.FindName("ViewBar")).IsVisible && Book.Zoom == 1, "the button on the bar leads back, to the zoom one had there");
        Same("41,61,81|", BreaksNow, "the breaks stay");
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        await Settle();
        Same(0.6, Book.Zoom, "each way of looking at it has its own zoom");
    }

    /// <summary>Drags the line before a row or column to another one.</summary>
    private void Drag(bool rows, int from, int to)
    {
        var a = Grid.PlaceOfBreak(rows, from) ?? throw new InvalidOperationException($"line {from} is not seen");
        var b = Grid.PlaceOfBreak(rows, to) ?? throw new InvalidOperationException($"line {to} is not seen");
        Grid.Press(a, false, 1, ModifierKeys.None);
        Grid.Move(rows ? new Point(a.X, (a.Y + b.Y) / 2) : new Point((a.X + b.X) / 2, a.Y));
        Grid.Move(rows ? new Point(a.X, b.Y) : new Point(b.X, a.Y));
        Grid.Release(rows ? new Point(a.X, b.Y) : new Point(b.X, a.Y));
    }

    // ---- 4: the same without the mouse, and where it is not simple ----

    private async Task ViewBreaksWork()
    {
        await LongList();
        Book.BreaksCommand.Execute(null);
        await Settle(200);
        Check(Book.ShownAs == ViewKind.Breaks && Book.Panel is BreaksPanel, "the panel shows the breaks as well");
        var panel = (BreaksPanel)Book.Panel!;
        Check(panel.Items.Count == 4 && panel.Items[0].ToString() == "Az 51. sorral – megtelt a papír" && panel.Summary.StartsWith("8 oldal", StringComparison.Ordinal), $"the list says where pages begin, and why: {panel.Summary} {string.Join(" / ", panel.Items)}");
        await Shot("breaks-panel", WholePanel);
        panel.UpCommand.Execute(null);
        panel.UpCommand.Execute(null);
        await Settle();
        Same("49|", BreaksNow, "a button moves it up, row by row");
        Check(panel.Chosen is { Line: 48, IsSet: true } && panel.Chosen.ToString().Contains("te adtad meg", StringComparison.Ordinal), "the same one stays chosen: " + panel.Chosen);
        panel.DownCommand.Execute(null);
        await Settle();
        Same("50|", BreaksNow, "and down");
        Go("C31");
        await Settle();
        Same("Kezdődjön a kijelölt 31. sorral", panel.HereText, "or it goes to the selected row");
        panel.HereCommand.Execute(null);
        await Settle();
        Same("31|", BreaksNow, "at once");
        panel.DropCommand.Execute(null);
        await Settle(250);
        Same("|", BreaksNow, "a break that was set can be taken away");
        Check(!panel.DropCommand.CanExecute(null), "one that comes from the paper cannot");
        panel.Chosen = panel.Items.First(i => !i.Rows);
        await Settle();
        Same("Egy oszloppal balra", panel.UpText, "for columns the buttons say left and right");
        panel.UpCommand.Execute(null);
        await Settle();
        Same("|I", BreaksNow, "and do that");
        Go("D20");
        panel.AddCommand.Execute("row");
        await Settle();
        Check(BreaksNow == "20|I" && panel.Chosen is { Rows: true, Line: 19 }, "a new one at the selected row, chosen at once");
        Usable("the panel for page breaks");
        panel.ClearCommand.Execute(null);
        await Settle(300);
        Same("|", BreaksNow, "all of them at once");

        // What is fitted to a number of pages has no breaks of its own in that direction.
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { FitWidth = true, FitHeight = true });
        await Settle(200);
        Same(1, Book.EdgesOf(Sheet).Pages!.Count, "fitted to one page there is one");
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { FitWidth = true, FitHeight = true, Tall = 3 });
        await Settle(600);
        var line = Book.EdgesOf(Sheet).MovableRows.Min();
        Same(null, Book.MoveBreak(true, line, line - 5), "a page that ends because of that cannot be moved");
        Check(Shell.Toast == Loc.Get("Break_Idle") && BreaksNow == "|", "and that is said");
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { FitWidth = true, FitHeight = false });
        await Settle(600);
        line = Book.EdgesOf(Sheet).MovableRows.Min();
        Shell.ShowToast("-");
        Same(line + 20, Book.MoveBreak(true, line, line + 20), "where the size goes by the width a break can be put further down");
        Check(Shell.Toast == Loc.Get("Break_Full") && PageSettings.Of(Sheet) is { FitWidth: true }, "but the paper is full before, and that is said: " + Shell.Toast);
        Check(Book.EdgesOf(Sheet).Pages!.SequenceEqual(Printed), "the pages are those that are printed");
        Book.Editor.SetPage(Sheet, new PageSettings());
        Book.Editor.ClearBreaks(Sheet);
        await Settle(600);
        Same(null, Book.MoveBreak(true, 50, 5000), "a page that ends by itself cannot be dragged away");
        Check(Shell.Toast == Loc.Get("Break_Own"), "and why is said");

        // Only some cells are printed.
        Go("B3:F120");
        Book.PrintAreaCommand.Execute(true);
        await Settle(200);
        Check(Book.EdgesOf(Sheet).Pages!.SequenceEqual(Printed) && Book.EdgesOf(Sheet).Pages![0] is { Row1: 2, Col1: 1, Col2: 5 }, "with an area to be printed");
        Go("A1");
        await Settle();
        await Shot("breaks-area");
        Check(!Book.EdgesOf(Sheet).MovableRows.Contains(2) && !Book.EdgesOf(Sheet).MovableCols.Contains(1), "its own edges are no breaks");
        Same(30, Book.MoveBreak(true, 52, 30), "a break inside it can be moved");
        Check(Book.EdgesOf(Sheet).Pages!.SequenceEqual(Printed), "and is printed so");
        Book.PrintAreaCommand.Execute(false);
        Book.Editor.ClearBreaks(Sheet);

        // Hidden rows, high rows, a sheet without anything.
        Go("A10:A20");
        Book.HideCommand.Execute("hideRows");
        await Settle(600);
        Check(Book.EdgesOf(Sheet).Pages!.SequenceEqual(Printed), "with hidden rows");
        Go("A1");
        panel = Book.Panel as BreaksPanel ?? panel;
        Book.ClosePanel();
        Book.AddSheetCommand.Execute(null);
        await Settle(200);
        Check(Book.ShownAs == ViewKind.Normal, "another sheet has a view of its own");
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        await Settle();
        await Shot("breaks-empty");
        Same(0, Book.EdgesOf(Sheet).Pages!.Count, "an empty sheet has no pages");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle();
        await Shot("paper-empty");
        Check(Grid.PapersSeen.Count > 0 && Grid.PapersSeen.All(p => p.Number is null), "as paper it has empty ones to write on");
        Type("első");
        await Settle(600);
        Check(Grid.PapersSeen.Any(p => p.Number == 0), "with something on it, the first one is printed");

        // Recorded and done again.
        await LongList();
        Book.RecordCommand.Execute(null);
        await Settle(200);
        Check(Book.IsRecording, "everything is recorded");
        Book.CutWindowCommand.Execute("rows");
        Book.CutWindowCommand.Execute("none");
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        Book.MoveBreak(true, 50, 40);
        Book.StopRecordingCommand.Execute(null);
        await Settle(200);
        var recording = Book.Book.Recordings[^1].Recording!;
        Same("CutWindowStep CutWindowStep LookAtStep MoveBreakStep", string.Join(' ', recording.Steps.Select(s => s.GetType().Name)), "the steps of a recording");
        Check(recording.Steps.All(s => StepText.What(s) is { Length: > 5 } t && !t.Contains("Step", StringComparison.Ordinal)), "said in words: " + string.Join(" / ", recording.Steps.Select(StepText.What)));
        Book.ClosePanel();
    }

    // ---- 5: sheets of paper ----

    /// <summary>On every sheet of paper that is seen are the cells that are printed on it, at the place where they are printed.</summary>
    private void PapersAreRight(string what)
    {
        var pages = new SheetPages(Sheet, PageSettings.Of(Sheet), Book.PicturesOf(Sheet), "", DateTime.Now);
        var wrong = new List<string>();
        foreach (var (number, paper) in Grid.PapersSeen.Where(p => p.Number is not null))
        {
            foreach (var (row, col, at) in pages.CornersOn(number!.Value))
            {
                var there = new Point(paper.X + (at.X * Book.Zoom), paper.Y + (at.Y * Book.Zoom));
                if (there.X < Grid.PlaceOf(false, 1).From + 2 || there.Y < Grid.PlaceOf(true, 1).From + 2 || there.X > Grid.ActualWidth - 3 || there.Y > Grid.ActualHeight - 3)
                {
                    continue;
                }
                if (Grid.CellAt(there) is not { } seen || seen.Row != row || seen.Col != col)
                {
                    wrong.Add($"page {number + 1}: {A1.Cell(row, col)} expected, {Grid.CellAt(there)?.ToString() ?? "nothing"} seen");
                }
            }
        }
        Check(wrong.Count == 0 && Grid.PapersSeen.Any(p => p.Number is not null), $"{what}: the same cells at the same places as on paper {string.Join("; ", wrong.Take(4))}");
    }

    private async Task ViewPaper()
    {
        await LongList();
        Go("A1:N1");
        Book.BoldCommand.Execute(null);
        Go("A1");
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { Header = "&CKöltségek &\"-,Bold\"2026", Footer = "&L&D&R&P. oldal / &N" });
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        Check(Book.ShownAs == ViewKind.Pages && Grid.PapersSeen.Count > 0, "sheets of paper");
        await Shot("paper");
        PapersAreRight("the first page");
        Grid.ScrollTo(45, 0);
        await Settle();
        await Shot("paper-between");
        PapersAreRight("between two pages");
        Same(2, Grid.PapersSeen.Select(p => p.Paper.Y).Distinct().Count(), "the end of one page and the beginning of the next");
        foreach (var zoom in new[] { 0.5, 0.75, 1.5, 0.35 })
        {
            Book.Zoom = zoom;
            await Settle();
            Grid.ScrollTo(48, 0);
            await Settle();
            PapersAreRight($"at {zoom * 100:0}%");
        }
        await Shot("paper-many");
        Book.Zoom = 1;

        // One goes on from page to page as in any list.
        Go("B49");
        Grid.BringIntoView(48, 1);
        // Where a screen reader is really listening it hears the next cells after that: the page is not the last word then.
        var told = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            Grid.Press(Key.Down, ModifierKeys.None);
            await Settle(20);
            told.Add(Grid.LastTold);
        }
        await Settle();
        Check(told.Contains("2. oldal"), "a screen reader hears that it is another page: " + string.Join(" | ", told));
        Check(Name(Book.Place.Active) == "B53" && Grid.RectOf(52, 1) is not null, "the arrows lead to the next page");
        Grid.Press(Key.End, ModifierKeys.Control);
        await Settle();
        Check(Name(Book.Place.Active) == "N180" && Grid.RectOf(179, 13) is not null, "Ctrl+End leads to the last cell, and it is seen");
        await Shot("paper-end");
        Grid.Press(Key.Down, ModifierKeys.None);
        Type("még egy");
        await Settle(600);
        Same("még egy", Shown("N181"), "one can go on writing below it");
        Grid.Press(Key.Home, ModifierKeys.Control);
        await Settle();
        Check(Name(Book.Place.Active) == "A1" && Grid.RectOf(0, 0) is not null && Book.Place.Top == 0, "and Ctrl+Home to the first page");
        for (var i = 0; i < 6; i++)
        {
            Grid.Press(Key.PageDown, ModifierKeys.None);
        }
        await Settle();
        Check(Book.Place.Top > 60 && Grid.RectOf(Book.Place.Active.Row, 0) is not null, "Page Down goes on over the pages");
        Tap(new Point(Grid.ActualWidth / 2, Grid.PapersSeen[0].Paper.Y - 6 > 40 ? Grid.PapersSeen[0].Paper.Y - 6 : 40));
        var steps = Book.Book.History.Position;

        // A double click beside the cells: header and paper.
        Go("A1");
        Grid.ScrollTo(0, 0);
        await Settle();
        var margin = new Point(Grid.PapersSeen[0].Paper.X + 200, Grid.PapersSeen[0].Paper.Y + 20);
        Grid.Press(margin, false, 1, ModifierKeys.None);
        Same("A1", Name(Book.Place.Active), "a click on the margin selects nothing");
        Grid.Press(margin, false, 2, ModifierKeys.None);
        await Settle(300);
        Check(Shell.Page is PrintPage, "a double click there leads to paper, margins and header");
        Shell.BackCommand.Execute(null);
        await Settle();
        Check(Book.ShownAs == ViewKind.Pages && Book.Book.History.Position == steps, "and back");

        // Every setting of the page is seen at once.
        foreach (var (page, what) in new (Func<PageSettings, PageSettings>, string)[]
        {
            (p => p with { Landscape = true }, "lying down"),
            (p => p with { Scale = 60 }, "at 60%"),
            (p => p with { FitWidth = true }, "fitted to the width"),
            (p => p with { Left = 2, Top = 2 }, "with wide margins"),
            (p => p with { Center = true, CenterDown = true, Scale = 70 }, "in the middle of the paper"),
            (p => p with { TitleRows = (0, 0), TitleCols = (0, 0) }, "with the header on every page"),
            (p => p with { Paper = 11 }, "on A5"),
        })
        {
            Book.Editor.SetPage(Sheet, page(new PageSettings { Header = "&CFej" }));
            Grid.ScrollTo(what.Contains("every") ? 48 : 0, 0);
            await Settle(150);
            PapersAreRight(what);
            await Shot("paper-" + what.Replace(' ', '-').Replace("%", "", StringComparison.Ordinal));
        }
        Book.Editor.SetPage(Sheet, new PageSettings());
    }

    // ---- 6: working on paper ----

    private async Task ViewPaperWork()
    {
        await LongList(120, 10);
        Book.FreezeCommand.Execute("row");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        Check(Sheet.FrozenRows == 0 && Shell.Toast == Loc.Get("View_Unfrozen"), "a frozen header lets go, and that is said");
        Same("undo.view", Book.Book.History.UndoName, "one step");
        Book.LookAtCommand.Execute(ViewKind.Normal);
        await Settle();
        Check(Sheet.FrozenRows == 1 && Book.ShownAs == ViewKind.Normal, "back in the usual view it is frozen again");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Sheet.FrozenRows == 0 && Book.ShownAs == ViewKind.Pages, "undone: paper again");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Sheet.FrozenRows == 1 && Book.ShownAs == ViewKind.Normal, "undone twice: as it was");
        Book.FreezeCommand.Execute("none");

        // Pictures, charts, notes, merged cells, a column that is made wider.
        Book.Editor.Merge(Sheet, Range("B3:D5"), true);
        Go("B8:C20");
        Book.AddShape("rect", "", new ShapeDress());
        await Settle();
        Book.ClosePanel();
        Book.ChoosePicture(null);
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        Grid.ScrollTo(0, 0);
        await Settle();
        await Shot("paper-things");
        PapersAreRight("with merged cells and a shape");
        var shape = Book.PicturesOf(Sheet)[0];
        var place = Grid.RectOf(shape)!.Value;
        var before = shape.Drawing.From;
        var grab = new Point(place.X + (place.Width / 2), place.Y + 8);
        Grid.Press(grab, false, 1, ModifierKeys.None);
        var (dx, dy) = (Grid.RectOf(1, 2)!.Value.X - Grid.RectOf(1, 1)!.Value.X, Grid.RectOf(9, 0)!.Value.Y - Grid.RectOf(7, 0)!.Value.Y);
        Grid.Move(new Point(grab.X + dx, grab.Y + dy));
        Grid.Release(new Point(grab.X + dx, grab.Y + dy));
        await Settle();
        var after = Book.PicturesOf(Sheet)[0].Drawing.From;
        Same((before.Row + 2, before.Col + 1), (after.Row, after.Col), "a shape is dragged by as many cells as the mouse says");
        Book.ChoosePicture(null);
        Grid.ScrollTo(44, 0);
        await Settle();
        shape = Book.PicturesOf(Sheet)[0];

        // Dragging cells over the edge of a page.
        Go("A47:A48");
        await Settle();
        var one = Grid.RectOf(46, 0)!.Value;
        var other = Grid.RectOf(51, 0)!.Value;
        Grid.Press(new Point(one.X + 20, one.Y), false, 1, ModifierKeys.None);
        Grid.Move(new Point(other.X + 20, other.Y + 3));
        Grid.Release(new Point(other.X + 20, other.Y + 3));
        await Settle(200);
        if (Shell.HasDialog)
        {
            await Answer(0);
        }
        await Settle(200);
        Same("4600", Shown("A52"), "cells are dragged to the next page: " + string.Join(" ", Enumerable.Range(45, 12).Select(r => Shown("A" + r))));
        Shell.UndoCommand.Execute(null);
        await Settle();

        // The width of a column with the mouse.
        Grid.ScrollTo(0, 0);
        await Settle();
        var wide = Sheet.ColumnAt(1)?.Width ?? Sheet.DefaultColWidth;
        var edge = new Point(Grid.RectOf(1, 1)!.Value.Right, 8);
        Grid.Press(edge, false, 1, ModifierKeys.None);
        Grid.Move(new Point(edge.X + 40, edge.Y));
        Grid.Release(new Point(edge.X + 40, edge.Y));
        await Settle(600);
        Check(Sheet.ColumnAt(1)!.Width > wide + 3 && Book.EdgesOf(Sheet).Pages!.SequenceEqual(Printed), $"a wider column, and other pages for it: {Sheet.ColumnAt(1)!.Width:0.0}");
        PapersAreRight("with a wider column");

        // Only some cells are printed: the others are on no paper, and nobody types where he sees nothing.
        Go("B2:C60");
        Book.Place.Select(Range("E70:F75"), add: true);
        Book.PrintAreaCommand.Execute(true);
        Go("A1");
        await Settle(300);
        await Shot("paper-area");
        PapersAreRight("with two areas to be printed");
        Check(Grid.RectOf(0, 0) is null, "a cell that is not printed is not seen");
        Go("C60");
        Grid.BringIntoView(59, 2);
        Grid.Press(Key.Down, ModifierKeys.None);
        await Settle();
        Same(69, Book.Place.Active.Row, "the arrows go on where there is paper again");
        Book.PrintAreaCommand.Execute(false);
        await Settle(200);

        // Formulas in place of results do not fit on paper: the sheet is shown as usual meanwhile.
        Book.ShowFormulasCommand.Execute(null);
        await Settle();
        Check(Book.ShownAs == ViewKind.Normal && Book.ViewText == Loc.Get("View_PaperFormulas"), "while formulas are shown there is no paper, and the bar says why");
        Book.ShowFormulasCommand.Execute(null);
        await Settle();
        Check(Book.ShownAs == ViewKind.Pages, "then it comes back");

        // Cut in two as well: the first page above, the last one below.
        Book.CutWindowCommand.Execute("rows");
        await Settle();
        Grid.ScrollPart(true, 1, 110);
        await Settle();
        await Shot("paper-cut");
        Check(Grid.IsCut(true) && Grid.PapersSeen.Count > 1, "paper in both parts");
        Book.CutWindowCommand.Execute("none");

        // With the filter and with hidden rows.
        Go("A5:A30");
        Book.HideCommand.Execute("hideRows");
        await Settle(600);
        Grid.ScrollTo(0, 0);
        await Settle();
        PapersAreRight("with hidden rows");
        Same(null, Book.Problem, "nothing went wrong");
    }

    // ---- 7: the whole screen ----

    private async Task ViewFull()
    {
        await LongList();
        var before = (_window.Left, _window.Top, _window.Width, _window.Height, _window.WindowStyle, _window.WindowState);
        var leave = (Button)_window.FindName("LeaveFull");
        Check(!leave.IsVisible, "in a window there is no button to leave the whole screen");
        var height = Grid.ActualHeight;
        var steps = Book.Book.History.Position;
        Shell.FullScreenCommand.Execute(null);
        await Settle(400);
        Check(Shell.IsFullScreen && _window.WindowStyle == WindowStyle.None && _window.ActualWidth >= SystemParameters.PrimaryScreenWidth - 2 && _window.ActualHeight >= SystemParameters.PrimaryScreenHeight - 2, $"the window covers the screen: {_window.ActualWidth:0} x {_window.ActualHeight:0} of {SystemParameters.PrimaryScreenWidth:0} x {SystemParameters.PrimaryScreenHeight:0}");
        Check(!View.Ribbon.IsVisible && Grid.ActualHeight > height + 80, $"the sheet has more room: {height:0} -> {Grid.ActualHeight:0}");
        Check(leave.IsVisible && leave.ActualHeight >= 44 && NameOf(leave) == Loc.Get("Full_Leave"), "a large button leads out");
        Check(Shell.Toast == Loc.Get("Full_Hint"), "and how to leave is said");
        Check(Book.Book.History.Position == steps && !_window.Topmost, "nothing changes in the workbook, and the window does not stay above others");
        await Shot("full");
        Grid.Focus();
        Go("B2");
        Type("5");
        Same("5", Shown("B2"), "one works as usual");

        // Esc: first what is open ends, then the whole screen.
        Grid.Editor.Begin("12", enterMode: true);
        Grid.Editor.OnKey(Key.Escape, ModifierKeys.None);
        Check(Shell.IsFullScreen, "Esc while typing only ends the typing");
        Book.CopyCommand.Execute(null);
        await Settle();
        if (Book.CopiedArea is not null)
        {
            Grid.Press(Key.Escape, ModifierKeys.None);
            Check(Shell.IsFullScreen && Book.CopiedArea is null, "the next one drops the frame around copied cells");
        }
        Grid.Press(Key.Escape, ModifierKeys.None);
        await Settle(300);
        Check(!Shell.IsFullScreen, "and then Esc leads out");
        Same(before, (_window.Left, _window.Top, _window.Width, _window.Height, _window.WindowStyle, _window.WindowState), "the window is what it was");
        Check(View.Ribbon.IsVisible && !leave.IsVisible, "with its buttons");

        Shell.FullScreenCommand.Execute(null);
        await Settle(200);
        Shell.PrintCommand.Execute(null);
        await Settle(300);
        Check(Shell.Page is PrintPage && leave.IsVisible, "on other pages the button is there, too");
        await Shot("full-print");
        Shell.BackCommand.Execute(null);
        await Settle();
        Press(leave);
        leave.Command.Execute(null);
        await Settle(200);
        Check(!Shell.IsFullScreen && _window.WindowStyle == WindowStyle.SingleBorderWindow, "the button leads out");

        // With very large letters.
        host.Settings.Update(s => s.TextScale = 2.5);
        await Settle(300);
        var small = Grid.ActualHeight;
        Shell.FullScreenCommand.Execute(null);
        await Settle(400);
        await Shot("full-250");
        Check(leave.IsVisible && leave.TranslatePoint(new Point(leave.ActualWidth, 0), (UIElement)_window.Content).X < ((FrameworkElement)_window.Content).ActualWidth && Grid.ActualHeight > small, $"at 250% the button is seen whole, and there is more room for the sheet: {small:0} -> {Grid.ActualHeight:0}");
        Shell.FullScreenCommand.Execute(null);
        host.Settings.Update(s => s.TextScale = 1);
        await Settle(300);
    }

    // ---- 8: files ----

    private async Task ViewFiles()
    {
        await LongList();
        Go("C7");
        Book.CutWindowCommand.Execute("both");
        await Settle();
        Grid.ScrollPart(true, 0, 3);
        Grid.ScrollPart(false, 0, 1);
        Grid.ScrollPart(true, 1, 99);
        Grid.ScrollPart(false, 1, 5);
        await Settle();
        Tap(InPart(1, 102, 7));
        await Settle();
        var (rows, cols) = (Grid.PageOf(true, 0), Grid.PageOf(false, 0));
        Book.AddSheetCommand.Execute(null);
        Fill("A1", ["1", "2"], ["3", "4"]);
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        Book.Zoom = 0.8;
        Book.AddSheetCommand.Execute(null);
        Fill("A1", ["1", "2"], ["3", "4"]);
        Book.Zoom = 1.2;
        Book.LookAtCommand.Execute(ViewKind.Pages);
        Book.Zoom = 0.7;
        Book.AddSheetCommand.Execute(null);
        Fill("A1", ["1", "2"], ["3", "4"]);
        Go("C4");
        Book.FreezeCommand.Execute("here");
        Grid.ScrollTo(20, 5);
        await Settle();
        var path = Path.Combine(OutDir, "views.xlsx");
        await File.WriteAllBytesAsync(path, Book.Write(path));
        await NewBook();
        await Shell.OpenAsync(path);
        await Until(() => Shell.Document is not null && Book.OpenedFrom == path, "the file is opened again");
        Same("Munka4", Sheet.Name, "on the sheet that was in front");
        Same((3, 2, 20, 5), (Sheet.FrozenRows, Sheet.FrozenCols, Book.Place.Top, Book.Place.Left), "frozen rows, and what was scrolled to");
        Book.Show(Book.Book.Sheets[0]);
        await Settle();
        Same((3, 1, 99, 5), (Book.Place.First(true, 0), Book.Place.First(false, 0), Book.Place.First(true, 1), Book.Place.First(false, 1)), "every part shows what it did");
        Same((rows, cols), (Grid.PageOf(true, 0), Grid.PageOf(false, 0)), "and as much of it");
        Same(("H103", true, true), (Name(Book.Place.Active), Book.Place.IsLow, Book.Place.IsRight), "the keyboard is in the same part");
        Book.Show(Book.Book.Sheets[1]);
        await Settle();
        Same((ViewKind.Breaks, 0.8), (Book.ShownAs, Book.Zoom), "the view with breaks, and its zoom");
        Book.LookAtCommand.Execute(ViewKind.Normal);
        Same(1.0, Book.Zoom, "the usual one has another");
        Book.Show(Book.Book.Sheets[2]);
        await Settle();
        Same((ViewKind.Pages, 0.7), (Book.ShownAs, Book.Zoom), "sheets of paper, and their zoom");
        Book.LookAtCommand.Execute(ViewKind.Normal);
        Same(1.2, Book.Zoom, "and the usual one its own");

        if (Environment.GetEnvironmentVariable("MATRIX_VIEWS") is { Length: > 0 } measured)
        {
            await AsExcelMovesThem(measured);
            return;
        }

        // What was made by Excel (the file and its description come from local-tools/tablazatkezelo/excel/views.ps1).
        foreach (var file in Directory.GetFiles(Path.Combine(Path.GetDirectoryName(OutDir)!), "views-*.xlsx"))
        {
            await NewBook();
            await Shell.OpenAsync(file);
            await Until(() => Shell.Document is not null && Book.OpenedFrom == file, Path.GetFileName(file) + " is opened");
            foreach (var sheet in Book.Book.Sheets.Where(s => s.IsWorksheet).ToList())
            {
                Book.Show(sheet);
                await Shot("excel-" + sheet.Name);
                Check(Grid.PlacesSeen > 0, "cells are seen on " + sheet.Name);
            }
        }
    }

    /// <summary>The same breaks moved as Excel has moved them (views.ps1 of the local tools has made the files): everything has to become as small, and the pages have to begin at the same rows and columns.</summary>
    private async Task AsExcelMovesThem(string folder)
    {
        foreach (var file in Directory.GetFiles(folder, "*-none.xlsx"))
        {
            var kind = Path.GetFileName(file)[..^"-none.xlsx".Length];
            foreach (var moved in Directory.GetFiles(folder, kind + "-*.seen.txt").Where(f => !f.Contains("-none", StringComparison.Ordinal)))
            {
                var to = Path.GetFileName(moved)[(kind.Length + 1)..^".seen.txt".Length];
                await NewBook();
                await Shell.OpenAsync(file);
                await Until(() => Shell.Document is not null && Book.OpenedFrom == file, "opened: " + Path.GetFileName(file));
                var rows = to[0] == 'A';
                A1.TryCell(to, out var r, out var c);
                var edges = Book.EdgesOf(Sheet);
                Book.MoveBreak(rows, (rows ? edges.MovableRows : edges.MovableCols).Min(), rows ? r : c);
                var now = Book.EdgesOf(Sheet);
                var seen = (await File.ReadAllTextAsync(moved)).Split('\n').Last(l => l.Contains("breaks down=", StringComparison.Ordinal));
                // For looking at them with Excel afterwards (views.ps1 -Look).
                var made = Path.Combine(OutDir, $"ours-{kind}-{to}.xlsx");
                await File.WriteAllBytesAsync(made, Book.Write(made));
                string[] Of(string name) => [.. System.Text.RegularExpressions.Regex.Match(seen, name + "=([^=]*?) \\w+=").Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)];
                var scale = PageSettings.Of(Sheet).Scale.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var ours = (now.MovableRows.Order().Select(i => i + 1 + (now.SetRows.Contains(i) ? "m" : "a")).ToList(), now.MovableCols.Order().Select(i => i + 1 + (now.SetCols.Contains(i) ? "m" : "a")).ToList());
                bool Alike(string[] excel, List<string> own) => excel.TakeWhile(x => x != "?").Zip(own).All(p => p.First == p.Second);
                var excels = System.Text.RegularExpressions.Regex.Match(seen, "scale=(\\d+)").Groups[1].Value;
                var says = $"{kind} {to}: {scale}% {string.Join(' ', ours.Item1)} | {string.Join(' ', ours.Item2)}; Excel: {seen.Trim()}";
                if (kind == "titles")
                {
                    // Excel leaves room for the titles on the first page as well, where they are not repeated: that makes everything smaller than it need be. (It divides our files as we do.)
                    Check(PageSettings.Of(Sheet).Scale >= int.Parse(excels, System.Globalization.CultureInfo.InvariantCulture), "not smaller than with Excel: " + says);
                    continue;
                }
                Check(excels == scale && Alike(Of("breaks down"), ours.Item1) && Alike(Of(" across"), ours.Item2), says);
            }
        }
    }

    // ---- 9: colours, large letters ----

    private async Task ViewLooks()
    {
        await LongList();
        foreach (var (theme, name) in new[] { (ThemeChoice.Dark, "dark"), (ThemeChoice.Neon, "neon") })
        {
            host.Settings.Update(s => s.Theme = theme);
            Appearance.ApplyTheme(theme);
            Book.CutWindowCommand.Execute("rows");
            await Shot(name + "-cut");
            Book.CutWindowCommand.Execute("none");
            Book.LookAtCommand.Execute(ViewKind.Breaks);
            await Shot(name + "-breaks");
            Book.LookAtCommand.Execute(ViewKind.Pages);
            Grid.ScrollTo(44, 0);
            await Shot(name + "-paper");
            Book.LookAtCommand.Execute(ViewKind.Normal);
        }
        host.Settings.Update(s => s.Theme = ThemeChoice.Light);
        Appearance.ApplyTheme(ThemeChoice.Light);
        View.Ribbon.Show(4);
        await Shot("buttons");
        Loc.Instance.SetLanguage("en");
        await Shot("english-buttons");
        Loc.Instance.SetLanguage("hu");
        foreach (var percent in (int[])[150, 250])
        {
            host.Settings.Update(s => s.TextScale = percent / 100.0);
            await Settle(300);
            foreach (var (what, act) in new (string, Action)[]
            {
                ("cut", () => Book.CutWindowCommand.Execute("rows")),
                ("breaks", () => { Book.CutWindowCommand.Execute("none"); Book.LookAtCommand.Execute(ViewKind.Breaks); }),
                ("paper", () => Book.LookAtCommand.Execute(ViewKind.Pages)),
                ("full-paper", () => Shell.IsFullScreen = true),
                ("full-cut", () => { Book.LookAtCommand.Execute(ViewKind.Normal); Book.CutWindowCommand.Execute("rows"); }),
            })
            {
                act();
                await Settle(250);
                await Shot($"{percent}-{what}");
                Check(Grid.ActualHeight > 60 && Grid.RectOf(Book.Place.Active.Row, Book.Place.Active.Col) is not null, $"at {percent}% the active cell is seen: {what}, {Grid.ActualHeight:0}");
            }
            Shell.IsFullScreen = false;
            Book.CutWindowCommand.Execute("none");
            await Settle(250);
            Book.BreaksCommand.Execute(null);
            await Settle(250);
            await Shot($"{percent}-panel");
            Book.ClosePanel();
            Book.LookAtCommand.Execute(ViewKind.Normal);
        }
        host.Settings.Update(s => s.TextScale = 1);
        await Settle(300);
        var nameless = All<ButtonBase>((FrameworkElement)_window.Content).Where(b => b.IsVisible && b is not RepeatButton && string.IsNullOrEmpty(NameOf(b)) && !All<TextBlock>(b).Any(t => t.Text.Length > 0)).ToList();
        Same(0, nameless.Count, "every button has a name for screen readers");
    }
}
