// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Shapes, arrows and boxes with words; filling by example, lists of one's own, and spelling.</summary>
internal sealed partial class UiTest
{
    private async Task Shapes()
    {
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { NewShapes, ChangedShapes, ShapesByMouse, ShapesOnPaper, ShapesOfExcel, ByExample, OwnLists, Spelled, WordLooks };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    private PictureInfo TheShape => Book.ChosenShape ?? throw new InvalidOperationException("no shape is chosen");

    private ShapePanel ShapesPanel => (ShapePanel)Book.Panel!;

    private Rect PlaceOfShape => View.Grid.Room.RectOf(TheShape.Drawing);

    private async Task NewShapes()
    {
        await NewBook();
        Fill("A1", ["Bevétel", "120"], ["Kiadás", "80"], ["Maradt", "=B1-B2"]);
        Go("D2");
        Book.ShapeCommand.Execute(null);
        await Settle(200);
        var panel = ShapesPanel;
        Check(panel is { IsNew: true, IsEditing: false } && panel.New.Id == "textBox" && panel.NewHasWords, "a box with words is offered first");
        Check(panel.Kinds.Count >= 35 && panel.Kinds.All(k => k.Text.Length > 0 && !k.Text.StartsWith("Shape_", StringComparison.Ordinal)) && panel.Kinds.Select(k => k.Text).Distinct().Count() == panel.Kinds.Count, $"{panel.Kinds.Count} kinds, each with a name of its own");
        await Shot("shape-new", WholePanel);
        Usable("a new shape");
        panel.NewText = "Ez maradt a hónap végén";
        panel.DefaultCommand!.Execute(null);
        await Settle(200);
        Check(panel.IsEditing && TheShape.Drawing.Kind == DrawingKind.Shape && TheShape.Shape!.Part.Text!.Plain == "Ez maradt a hónap végén", "it lies on the sheet, and is chosen");
        Same(new CellPos(1, 3), TheShape.Drawing.From, "at the selected cell");
        Same("Ez maradt a hónap végén", TheShape.Label, "it is called by its words");
        await Shot("shape-box");
        Usable("a shape");
        // An arrow, by the panel again.
        panel.NewCommand.Execute(null);
        await Settle(200);
        panel = ShapesPanel;
        Check(panel.IsNew && Book.ChosenPicture is null, "another one");
        panel.New = panel.Kinds.First(k => k.Id == "arrowLine");
        Check(!panel.NewHasWords, "a line has no words");
        Go("B6");
        panel.MakeCommand.Execute(null);
        await Settle(200);
        Check(panel is { IsLine: true, HasWords: false, CanFill: false, CanTurn: false } && panel.End!.Value == "triangle" && panel.Begin!.Value == "none" && PlaceOfShape is { Width: > 180, Height: < 0.6 }, "an arrow to the right");
        await Shot("shape-arrow");
        Usable("a line");
        // Each is one step.
        Shell.UndoCommand.Execute(null);
        Same(1, Book.PicturesOf(Sheet).Count, "the arrow is undone");
        Shell.RedoCommand.Execute(null);
        Same(2, Book.PicturesOf(Sheet).Count, "and there again");
        // All kinds, one after the other: each can be seen.
        await NewBook();
        var n = 0;
        foreach (var kind in ((ShapePanel)OpenShapes()).Kinds)
        {
            Go($"{(char)('A' + (n % 6 * 3))}{1 + (n / 6 * 7)}");
            Check(Book.AddShape(kind.Kind, kind.Kind == ShapeKinds.TextBox ? "Szöveg" : "", kind.Look), kind.Id);
            n++;
        }
        Check(Book.PicturesOf(Sheet).All(p => p.IsShape && p.KindText.Length > 0), $"{n} shapes, all of them drawn");
        Book.ClosePanel();
        Book.ChoosePicture(null);
        Book.Zoom = 0.6;
        View.Grid.ScrollTo(0, 0);
        await Settle(300);
        await Shot("shape-all");
        Book.Zoom = 1;
        PanelViewModel OpenShapes()
        {
            Book.ShapeCommand.Execute(null);
            return Book.Panel!;
        }
    }

    private async Task ChangedShapes()
    {
        await NewBook();
        // Far enough from the edge: turned, it needs room to the left.
        Go("E2");
        Book.AddShape("roundRect", "Fontos", new ShapeDress { TextSize = 14 });
        Book.ShapeCommand.Execute(null);
        await Settle(200);
        var panel = ShapesPanel;
        ShapePart Part() => TheShape.Shape!.Part;
        ShapeRun Run() => Part().Text!.Paragraphs[0].Runs[0];
        panel.FillCommand.Execute(0xFFC000);
        Check(Part().Fill is PlainFill { Ink.Color.Value: 0xFFC000 }, "filled with yellow");
        panel.LineCommand.Execute(-1);
        Check(Part().Line is null && panel.Width is null, "without an edge");
        panel.Width = panel.Widths.First(w => w.Value == 4.5);
        Check(Part().Line is { Width: 4.5 }, "with a thick one");
        panel.Dash = panel.Dashes.First(d => d.Value == "dash");
        Check(Part().Line is { Dash: "dash" }, "a dashed one");
        panel.InkCommand.Execute(0xC00000);
        panel.Bold = true;
        panel.Size = panel.Sizes.First(s => s.Value == 24);
        Check(Run() is { Ink.Color.Value: 0xC00000, Bold: true, Size: 24 }, "large red letters");
        panel.SideCommand.Execute("Left");
        Check(panel is { IsAtLeft: true, IsAtCenter: false }, "at the left");
        panel.Clear = true;
        Check(panel.Clear && Part().Fill is PlainFill { Ink: { Alpha: 0.5, Color.Value: 0xFFC000 } }, "one can see through it");
        // Words that need more room make it higher, in the same step.
        var before = PlaceOfShape;
        var steps = Book.Book.History.Position;
        panel.Text = "Fontos! Ezt a számlát még ebben a hónapban be kell fizetni, különben kikapcsolják a villanyt.";
        panel.Commit();
        await Settle();
        Check(PlaceOfShape.Height > before.Height + 40 && Math.Abs(PlaceOfShape.Width - before.Width) < 1, $"higher: {before.Height:0} -> {PlaceOfShape.Height:0}");
        Check(Run() is { Bold: true, Size: 24, Ink.Color.Value: 0xC00000 }, "the letters look as before");
        await Shot("shape-changed");
        Shell.UndoCommand.Execute(null);
        Check(Book.Book.History.Position == steps && Math.Abs(PlaceOfShape.Height - before.Height) < 0.6 && panel.Text == "Fontos", "both undone in one step");
        Shell.RedoCommand.Execute(null);
        // Turned, and in the mirror.
        before = PlaceOfShape;
        panel.TurnCommand.Execute(90.0);
        await Settle();
        Check(TheShape.Turn == 90 && Math.Abs(PlaceOfShape.Width - before.Height) < 1 && Math.Abs(PlaceOfShape.Height - before.Width) < 1, "a quarter to the right: its box lies across");
        panel.TurnCommand.Execute(15.0);
        Same(Loc.F("Shape_TurnNow", "105"), panel.TurnText, "and a little more");
        await Shot("shape-turned");
        panel.TurnCommand.Execute(-90.0);
        panel.TurnCommand.Execute(-15.0);
        Check(TheShape.Turn == 0 && (PlaceOfShape.TopLeft - before.TopLeft).Length < 1.5 && Math.Abs(PlaceOfShape.Width - before.Width) < 1, $"back where it was: {before} -> {PlaceOfShape}");
        panel.FlipCommand.Execute("x");
        Check(TheShape.Flips == (true, false), "in a mirror");
        panel.FlipCommand.Execute("x");
        // Another shape of the same kind.
        panel.OthersCommand.Execute(null);
        await Settle();
        Check(panel.ShowsOthers && panel.Other!.Kind == "roundRect" && panel.Others.All(k => !ShapeKinds.IsLine(k.Kind)), "the others are shown");
        panel.Other = panel.Others.First(k => k.Kind == "wedgeRoundRectCallout");
        Check(Part().Preset == "wedgeRoundRectCallout" && Part().Text!.Plain.StartsWith("Fontos!", StringComparison.Ordinal), "a speech bubble with the same words");
        await Shot("shape-others", WholePanel);
        Usable("a shape and the others");
        // Over and under each other.
        Go("F3");
        Book.AddShape("ellipse", "", new ShapeDress());
        Same(1, TheShape.Drawing.Index, "the new one lies over the old one");
        panel = ShapesPanel;
        panel.OrderCommand.Execute("Back");
        Check(TheShape.Drawing.Index == 0 && Part().Preset == "ellipse", "under it, and still chosen");
        panel.OrderCommand.Execute("Forward");
        Same(1, TheShape.Drawing.Index, "over it again");
        // Copied and pasted, on another sheet too.
        Book.CopyPicture(TheShape, false);
        Check(host.Clipboard.GetPicture() is { Length: > 200 }, "its picture is on the clipboard for other programs");
        Book.PasteCommand.Execute(null);
        await Settle();
        Check(Book.PicturesOf(Sheet).Count == 3 && Part().Preset == "ellipse" && TheShape.Drawing.Index == 2, "a copy, chosen");
        Check(Book.PicturesOf(Sheet).Select(p => p.Name).Distinct().Count() == 3, "with a name of its own");
        Book.CopyPicture(TheShape, true);
        Same(3, Book.PicturesOf(Sheet).Count, "one that is cut stays until it is pasted");
        Book.AddSheetCommand.Execute(null);
        await Settle();
        Book.PasteCommand.Execute(null);
        await Settle();
        Same("1|2", $"{Book.PicturesOf(Sheet).Count}|{Book.PicturesOf(Book.Book.Sheets[0]).Count}", "it has moved to the other sheet");
        // Into another workbook.
        Book.CopyPicture(TheShape, false);
        var home = _window;
        await NewBook();
        Book.PasteCommand.Execute(null);
        await Settle();
        Check(Book.PicturesOf(Sheet) is [{ IsShape: true, Shape.Part.Preset: "ellipse" }], "and into another workbook");
        Book.Editor.Book.History.Undo();
        Same(0, Book.PicturesOf(Sheet).Count, "undone");
        _ = home;
    }

    private async Task ShapesByMouse()
    {
        await NewBook();
        Fill("A1", ["1", "2", "3", "4", "5", "6"], ["1", "2", "3", "4", "5", "6"]);
        Go("B4");
        Book.AddShape("line", "", new ShapeDress { Width = 2.25 });
        await Settle(200);
        Rect Seen() => View.Grid.RectOf(TheShape)!.Value;
        var line = Seen();
        // Its end goes where it is dragged, also over to the other side.
        DragFromTo(line.BottomRight, line.TopLeft + new Vector(100, 130));
        await Settle();
        Check(PlaceOfShape is { Width: > 95 and < 105, Height: > 125 and < 135 } && TheShape.Flips == (false, false), $"the end is dragged down: {PlaceOfShape}");
        line = Seen();
        DragFromTo(line.BottomRight, line.TopLeft + new Vector(-50, 60));
        await Settle();
        Check(TheShape.Flips == (true, false) && PlaceOfShape is { Width: > 45 and < 55 }, "to the left of its beginning");
        await Shot("shape-line-end");
        line = Seen();
        DragFromTo(line.TopRight, line.BottomLeft + new Vector(120, 4));
        await Settle();
        Check(PlaceOfShape.Height < 0.6 && PlaceOfShape.Width > 110, "nearly straight becomes straight");
        Shell.UndoCommand.Execute(null);
        await Settle();
        // Only the line itself is hit, not the box around it.
        line = Seen();
        Book.ChoosePicture(null);
        Click(new Point(line.Left + 4, line.Top + 4));
        Check(Book.ChosenPicture is null, "beside the line the cell is meant");
        Click(new Point(line.Left + (line.Width / 2) + 2, line.Top + (line.Height / 2)));
        Check(Book.ChosenPicture is not null, "on the line it is chosen");
        // The same for a frame that nothing fills.
        Go("F4");
        Book.AddShape("rect", "", new ShapeDress { Fill = -1 });
        await Settle();
        var frame = Seen();
        Book.ChoosePicture(null);
        Click(new Point(frame.Left + (frame.Width / 2), frame.Top + (frame.Height / 2)));
        Check(Book.ChosenPicture is null, "through an empty frame the cell is clicked");
        Click(new Point(frame.Left + 2, frame.Top + (frame.Height / 2)));
        Check(Book.ChosenPicture is not null, "its edge chooses it");
        // Moved by its edge, turned and deleted with the keys.
        var was = PlaceOfShape;
        DragFromTo(new Point(frame.Left + 2, frame.Top + 30), new Point(frame.Left + 62, frame.Top + 70));
        await Settle();
        Check(Math.Abs(PlaceOfShape.X - was.X - 60) < 1.5 && Math.Abs(PlaceOfShape.Y - was.Y - 40) < 1.5, "dragged by its edge");
        View.Grid.Press(Key.Right, ModifierKeys.Alt);
        Same(15.0, TheShape.Turn, "Alt and an arrow turn it");
        View.Grid.Press(Key.Left, ModifierKeys.Alt);
        // Letters typed now are its words, and not those of the cell.
        var cell = Book.Place.Active;
        View.Grid.RaiseEvent(new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice, new TextComposition(InputManager.Current, View.Grid, "S")) { RoutedEvent = UIElement.TextInputEvent });
        await Settle(250);
        Check(Book.Panel is ShapePanel { Text: "S" } && Sheet.Cells.Get(cell.Row, cell.Col) is not { Constant.IsText: true }, "typing writes on the shape");
        Check(FocusManager.GetFocusedElement(_window) is EndTextBox { CaretIndex: 1 }, "and goes on in its field");
        ShapesPanel.Text = "Szia";
        Book.ClosePanel();
        Same("Szia", TheShape.Shape!.Part.Text!.Plain, "kept when the panel closes");
        await Settle();
        Click(MiddleOf("A1"));
        Check(Book.ChosenPicture is null, "a click on a cell lets it go");
        Click(new Point(Rect(1).Left + 20, Rect(1).Top + (Rect(1).Height / 2)), clicks: 2);
        await Settle(200);
        Check(Book.Panel is ShapePanel { IsEditing: true }, "a double click opens it");
        Book.ClosePanel();
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        Same(1, Book.PicturesOf(Sheet).Count, "Delete takes it away");
        Rect Rect(int i) => View.Grid.RectOf(Book.PicturesOf(Sheet)[i])!.Value;
        // The menu of the right button.
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        var menu = Ribbon.PictureMenu(Book);
        Check(menu.Items.OfType<MenuItem>().Any(i => i.Command == Book.ShapeCommand) && menu.Items.OfType<MenuItem>().Any(i => i.HasItems), "the right button offers to change it");
    }

    /// <summary>What is on the paper and in the PDF is what is on the screen.</summary>
    private async Task ShapesOnPaper()
    {
        await NewBook();
        var n = 0;
        foreach (var kind in ShapeGeometry.Names.Where(k => ShapeKinds.CanMake(k) && !ShapeKinds.IsLine(k)))
        {
            Go($"{(char)('A' + (n % 8 * 2))}{1 + (n / 8 * 4)}");
            var room = View.Grid.Room;
            var at = room.At(Book.Place.Active.Row, Book.Place.Active.Col);
            Book.Editor.AddShape(Sheet, kind, room.PlaceOf(new Rect(at.X + 8, at.Y + 6, 96, 60)), n % 5 == 0 ? "Szöveg" : "", new ShapeDress { TextSize = 9, Fill = n % 7 == 3 ? 0x92D050 : null, Dash = n % 6 == 2 ? "sysDash" : null, Clear = n % 7 == 3 ? 0.4 : null });
            n++;
        }
        Go("A110");
        foreach (var (kind, head) in new[] { ("straightConnector1", "triangle"), ("bentConnector3", "arrow"), ("curvedConnector3", "stealth"), ("line", "oval"), ("bentConnector2", "diamond") })
        {
            var room = View.Grid.Room;
            Book.Editor.AddShape(Sheet, kind, room.PlaceOf(new Rect(20 + (n++ % 8 * 130), room.At(109, 0).Y, 100, 50)), "", new ShapeDress { Width = 3, End = head, Begin = head }, flipY: n % 2 == 0);
        }
        Check(Book.PicturesOf(Sheet).All(p => p.IsShape), $"{n} shapes");
        await Shot("paper-screen");
        var pages = WholeBook(Book);
        var path = Path.Combine(OutDir, "alakzatok.pdf");
        WritePdf(pages, path, "Alakzatok");
        var pdf = new DrawnPdf(path);
        Check(pages.PageCount >= 2 && (await pdf.SizesAsync()).Count == pages.PageCount, $"{pages.PageCount} pages");
        for (var i = 0; i < pages.PageCount; i++)
        {
            var (squares, most) = await Apart(pages, pdf, i, Path.Combine(OutDir, $"shapes-{i + 1}"));
            Check(squares < 1 && most < 110, $"page {i + 1} of the PDF looks as it is printed ({squares:0.0}, {most:0})");
        }
        // The paper beside the screen: the same drawing in the same place of its cell, whatever the paper makes of the cells.
        foreach (var p in Book.PicturesOf(Sheet).Where((_, i) => i % 9 == 0))
        {
            var size = View.Grid.Room.RectOf(p.Drawing).Size;
            byte[] Look(Matrix.Sheets.UI.Grid.TextMaker texts)
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 140, 110));
                    new Matrix.Sheets.UI.Grid.ShapePainter(texts, Colors.White, false).Draw(dc, p.Shape!, new Rect(new Point(20, 20), size), 1);
                }
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(280, 220, 192, 192, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var dots = new byte[280 * 220 * 4];
                bitmap.CopyPixels(dots, 280 * 4, 0);
                return dots;
            }
            var (screen, paper) = (Look(View.Grid.Painter.Texts), Look(new Matrix.Sheets.UI.Grid.TextMaker(1, FontWeights.Normal, 6)));
            var apart = screen.Zip(paper, (a, b) => Math.Abs(a - b) > 60 ? 1 : 0).Sum();
            Check(apart < 60, $"{p.Shape!.Part.Preset}: on the screen as on paper ({apart})");
        }
    }

    /// <summary>Workbooks Excel has made: nothing is fetched or opened by itself, and a link only after a yes.</summary>
    private async Task ShapesOfExcel()
    {
        foreach (var name in new[] { "shapes-looks.xlsx", "shapes-groups.xlsx" })
        {
            var path = Path.Combine(host.Paths.DataDir, name);
            if (!File.Exists(path))
            {
                Check(false, name + " is there");
                return;
            }
            Opener.Opened.Clear();
            await NewBook();
            await Shell.OpenAsync(path);
            await Settle(400);
            Same(path, Shell.FilePath, name + " opened");
            Check(!Shell.HasDialog && Book.Book.Notices.Count == 0 && Opener.Opened.Count == 0, name + " opens without a question");
            var all = Book.PicturesOf(Sheet).Where(p => p.IsShape).ToList();
            Check(all.Count >= 3 && all.All(p => p.Label.Length > 0 && p.KindText.Length > 0), $"{all.Count} shapes can be told by a name");
            await Shot(Path.GetFileNameWithoutExtension(name));
            foreach (var shape in all)
            {
                Book.ChoosePicture(shape);
                Book.ShapeCommand.Execute(null);
                await Settle(30);
                Check(Book.Panel is ShapePanel { IsEditing: true }, "its panel opens: " + shape.Label);
            }
            Usable("a shape of Excel");
            Same(0, Opener.Opened.Count, "looking at them starts nothing");
            if (all.FirstOrDefault(p => p.Drawing.Link is { Length: > 0 }) is { } linked)
            {
                Book.ChoosePicture(linked);
                Book.OpenShapeLinkCommand.Execute(null);
                await Settle();
                Check(Shell.HasDialog && Opener.Opened.Count == 0, "a link asks first");
                await Answer(-1);
                Same(0, Opener.Opened.Count, "a no is a no");
            }
            Book.ClosePanel();
        }
        // Hundreds of damaged ones: they are drawn or not, on the screen and on paper, and nothing is opened.
        Opener.Opened.Clear();
        await NewBook();
        await Shell.OpenAsync(Path.Combine(host.Paths.DataDir, "shapes-damaged.xlsx"));
        await Settle(400);
        var damaged = Book.PicturesOf(Sheet).Where(p => p.Shape is not null).ToList();
        Check(damaged.Count > 100, $"{damaged.Count} damaged shapes are there");
        foreach (var turns in new[] { 0.6, 1, 2 })
        {
            foreach (var shape in damaged)
            {
                foreach (var size in new[] { new Size(120, 60), new Size(0, 40), new Size(3, 900) })
                {
                    var visual = new DrawingVisual();
                    using var dc = visual.RenderOpen();
                    new Matrix.Sheets.UI.Grid.ShapePainter(View.Grid.Painter.Texts, Colors.White, turns > 1).Draw(dc, shape.Shape!, new Rect(new Point(20, 20), size), turns);
                }
            }
            await Settle(10);
        }
        Check(true, "each was drawn in nine sizes");
        for (var row = 0; row < 60; row += 12)
        {
            View.Grid.ScrollTo(row, 0);
            await Settle(60);
        }
        await Shot("shapes-damaged");
        // Some claim to be as large as a thousand pages: a few of them are enough.
        Go("A1:P80");
        Book.PrintAreaCommand.Execute(true);
        var few = WholeBook(Book);
        Check(few.PageCount is > 0 and < 12, $"{few.PageCount} pages");
        WritePdf(few, Path.Combine(OutDir, "serult.pdf"), "Serult");
        Check(new FileInfo(Path.Combine(OutDir, "serult.pdf")).Length > 1000 && Opener.Opened.Count == 0, "and written into a PDF");
    }

    private async Task ByExample()
    {
        await NewBook();
        Fill("A1", ["Név", "Vezetéknév", "Üdvözlés"], ["Kovács János", "Kovács"], ["Nagy Éva"], ["Tóth Anna Mária"], ["Kis Pál"]);
        // The key alone, right after the example was typed.
        Go("B3");
        View.Grid.Press(Key.E, ModifierKeys.Control);
        await Settle();
        Same("Nagy|Tóth|Kis", $"{Text("B3")}|{Text("B4")}|{Text("B5")}", "Ctrl+E fills the column");
        await Shot("flash-done");
        Shell.UndoCommand.Execute(null);
        Check(Text("B3").Length == 0 && Text("B5").Length == 0, "in one step");
        // By the panel: what it has understood is told before anything is written.
        Fill("C2", ["Kedves János!"]);
        Go("C2");
        Book.FlashPanelCommand.Execute(null);
        await Settle(200);
        var panel = (FlashPanel)Book.Panel!;
        Check(panel.Rule is { Length: > 10 }, "the rule is told: " + panel.Rule);
        Check(panel is { HasSamples: true, Problem: null, Done: null } && panel.Samples[0] is { Beside: "Nagy Éva", Result: "Kedves Éva!" }, "and what comes of it");
        Check(Text("C3").Length == 0, "nothing is written yet");
        await Shot("flash-panel", WholePanel);
        Usable("filling by example");
        panel.FillCommand.Execute(null);
        await Settle(200);
        Same("Kedves Éva!|Kedves Pál!", $"{Text("C3")}|{Text("C5")}", "filled");
        Check(panel is { Done.Length: > 10, Problem: null }, "and said so: " + panel.Done);
        await Shot("flash-filled", WholePanel);
        // One that is wrong is typed over; the button learns from it.
        var wrong = Text("C4");
        Fill("C4", [wrong == "Kedves Mária!" ? "Kedves Anna!" : "Kedves Mária!"]);
        Go("C4");
        await Settle(200);
        panel.FillCommand.Execute(null);
        await Settle(200);
        Check(Text("C3") == "Kedves Éva!" && Text("C5") == "Kedves Pál!" && Text("C4") != wrong && Shell.Toast is { Length: > 0 }, $"typed over it stays: {Text("C4")}");
        // Where there is nothing to learn from, it says what is missing.
        Go("E2");
        await Settle(200);
        Check(panel is { Problem.Length: > 20, HasSamples: false }, "it asks for an example: " + panel.Problem);
        await Shot("flash-nothing", WholePanel);
        Usable("filling without an example");
        Book.ClosePanel();
        string Text(string at) => A1.TryCell(at, out var r, out var c) ? Sheet.ValueAt(r, c).ToString() ?? "" : "";
    }

    private async Task OwnLists()
    {
        await NewBook();
        Book.SheetsModule.ChangeSettings(s => s.FillLists.Clear());
        Book.OwnListsCommand.Execute(null);
        await Settle(200);
        var panel = (OwnListsPanel)Book.Panel!;
        Check(!panel.HasLists && panel.Text.Length == 0, "there are none at first");
        panel.Text = "Anya";
        panel.SaveCommand.Execute(null);
        Check(panel is { Problem.Length: > 0, HasLists: false }, "one word is no list");
        panel.Text = "1\n2\n3";
        panel.SaveCommand.Execute(null);
        Check(panel is { Problem.Length: > 0, HasLists: false }, "numbers go on by themselves");
        panel.Text = "Anya, Apa, Zsófi, Bence";
        panel.SaveCommand.Execute(null);
        await Settle(200);
        Check(panel is { Problem: null, HasLists: true } && panel.Selected!.Words == "Anya\nApa\nZsófi\nBence", "beside each other they are a list as well");
        await Shot("lists", WholePanel);
        Usable("lists");
        // The way of the keys leads through the line of the formulas as well, where typing begins.
        Book.FinishTyping();
        Fill("A1", ["Zsófi"]);
        Go("A1");
        DragFromTo(Corner(0, 0), MiddleOf("A4"));
        await Settle(200);
        Same("Zsófi|Bence|Anya|Apa", string.Join("|", Enumerable.Range(0, 4).Select(r => Sheet.ValueAt(r, 0).ToString())), "pulled down by its corner it goes on");
        // Out of cells.
        Fill("C1", ["reggel"], ["délután"], ["éjjel"]);
        Go("C1:C3");
        panel.TakeCommand.Execute(null);
        Same("reggel\ndélután\néjjel", panel.Text, "the words of the cells");
        Same(Loc.Get("Lists_Add"), panel.SaveText, "a new one");
        panel.SaveCommand.Execute(null);
        Same(2, panel.Lists.Count, "two lists");
        // Another window knows it at once.
        var first = _window;
        await NewBook();
        Fill("A1", ["délután"]);
        Go("A1:A3");
        Book.FillDownCommand.Execute(null);
        await Settle();
        Book.Editor.Fill(Sheet, new Area(0, 0, 0, 0), new Area(0, 0, 2, 0));
        Same("délután|éjjel|reggel", string.Join("|", Enumerable.Range(0, 3).Select(r => Sheet.ValueAt(r, 0).ToString())), "a new workbook has them too");
        // Windows that are open already learn of every change as well.
        var other = host.NewWindow();
        other.ViewModel.NewCommand.Execute(null);
        await Settle(200);
        Same(2, ((WorkbookViewModel)other.ViewModel.Document!).Editor.OwnLists.Count, "another window has them");
        Book.OwnListsCommand.Execute(null);
        await Settle(200);
        panel = (OwnListsPanel)Book.Panel!;
        panel.Selected = panel.Lists[0];
        panel.Text = "Anya\nApa\nZsófi";
        panel.SaveCommand.Execute(null);
        Check(panel.Lists.Count == 2 && panel.Lists[0].Count == 3, "changed, and not added again");
        panel.DeleteCommand.Execute(null);
        Check(panel.Lists.Count == 1 && Book.SheetsModule.Settings.FillLists is ["reggel\ndélután\néjjel"], "deleted");
        panel.DeleteCommand.Execute(null);
        Check(!panel.HasLists && panel.Text.Length == 0, "all of them");
        Same(0, ((WorkbookViewModel)other.ViewModel.Document!).Editor.OwnLists.Count, "and there are none in the other window");
        other.Close();
        Book.ClosePanel();
        _ = first;
        Point Corner(int row, int col)
        {
            var r = View.Grid.RectOf(row, col)!.Value;
            return new Point(r.Right - 1, r.Bottom - 1);
        }
    }

    private async Task Spelled()
    {
        var windows = host.Spelling;
        // What Windows itself knows: it is only asked, nothing is told to it.
        if (windows.Knows("en-US"))
        {
            Check(windows.Check("en-US", "This is a tset of words") is [(10, 4)], "Windows finds the wrong word");
            Check(windows.Suggest("en-US", "tset").Contains("test"), "and knows what was meant");
            Check(windows.Check("en-US", "This is right") is [], "and nothing in what is right");
        }
        Check(!windows.Knows("xx-YY") && windows.Check("xx-YY", "akármi") is [] && windows.Suggest("xx-YY", "akármi") is [], "a language nobody knows has no dictionary");
        var words = new Matrix.Shell.TestSpelling();
        host.Spelling = words;
        try
        {
            await NewBook();
            Fill("A1", ["Alma almma", "12", "=\"hibbás\""], ["körrte", "alma és körrte"], ["Zsuzsi"]);
            Go("D6");
            Book.AddShape("rect", "Szépp körte", new ShapeDress());
            Go("A1");
            // Without a dictionary it says what can be done.
            View.Grid.Press(Key.F7, ModifierKeys.None);
            await Settle(200);
            var panel = (SpellingPanel)Book.Panel!;
            Check(panel is { IsMissing: true, HasWord: false, IsOver: false } && panel.Language.Value == "hu-HU" && panel.MissingText.Contains("magyar", StringComparison.Ordinal), "no dictionary for Hungarian");
            await Shot("spelling-missing", WholePanel);
            Usable("spelling without a dictionary");
            Opener.Opened.Clear();
            panel.SettingsCommand.Execute(null);
            Same("settings: languages", Opener.Opened[^1], "the page of Windows is only shown");
            words.Words["hu-HU"] = [.. "alma körte és szép".Split(' ')];
            panel.AgainCommand.Execute(null);
            await Settle(300);
            Check(panel is { IsMissing: false, HasWord: true, Word: "almma" } && Book.Place.Active == new CellPos(0, 0), "the first wrong word, and its cell is shown");
            Check(panel.Suggestions.Contains("alma") && panel.With == "alma", "with what was meant");
            await Shot("spelling-word", WholePanel);
            await Shot("spelling-sheet");
            Usable("a wrong word");
            panel.FixCommand.Execute(null);
            await Settle(300);
            Same("Alma alma|körrte", Sheet.ValueAt(0, 0) + "|" + panel.Word, "put right, and the next one");
            Check(Book.Place.Active == new CellPos(1, 0), "in its cell");
            panel.With = "körte";
            panel.FixAllCommand.Execute(null);
            await Settle(300);
            Same("körte|alma és körte|Zsuzsi", $"{Sheet.ValueAt(1, 0)}|{Sheet.ValueAt(1, 1)}|{panel.Word}", "everywhere at once");
            // A name is right: this program remembers it.
            panel.KeepCommand.Execute(null);
            await Settle(300);
            Check(Book.SheetsModule.Settings.KnownWords.Contains("Zsuzsi") && !words.Words["hu-HU"].Contains("Zsuzsi"), "kept here, and not in the dictionary");
            Check(panel.Word == "Szépp" && Book.ChosenShape is not null, "then the words on the shape");
            await Shot("spelling-shape");
            panel.With = "Szép";
            panel.FixCommand.Execute(null);
            await Settle(300);
            Check(panel is { IsOver: true, HasWord: false } && panel.Result == Loc.F("Spell_DoneChanged", 4) && Book.PicturesOf(Sheet)[0].Label == "Szép körte", "done: " + panel.Result);
            await Shot("spelling-done", WholePanel);
            Usable("spelling, done");
            Shell.UndoCommand.Execute(null);
            Shell.UndoCommand.Execute(null);
            Same("körrte|alma és körrte", $"{Sheet.ValueAt(1, 0)}|{Sheet.ValueAt(1, 1)}", "taken back step by step");
            // Only what is selected; and a word that stays as it is.
            Go("A2:B2");
            panel.AgainCommand.Execute(null);
            await Settle(300);
            Same("körrte", panel.Word, "in the selected cells");
            panel.SkipCommand.Execute(null);
            await Settle(300);
            Check(panel.HasWord && Book.Place.Active == new CellPos(1, 1), "the next cell with the same word");
            panel.SkipAllCommand.Execute(null);
            await Settle(300);
            Check(panel.IsOver && panel.Result == Loc.Get("Spell_Done"), "nothing changed, and the shape was not asked about");
            // Another language, and another sheet.
            words.Words["en-US"] = ["apple"];
            panel.Language = panel.Languages.First(l => l.Value == "en-US");
            await Settle(300);
            Check(panel.HasWord, "in English it is all wrong");
            Book.AddSheetCommand.Execute(null);
            await Settle(300);
            Check(panel is { HasWord: false, IsMissing: false }, "a new sheet has no words");
            // A long list can be stopped: it does not say that it is done, and goes on from there.
            Fill("A1", [.. Enumerable.Range(0, 1500).Select(r => new object[] { r == 1499 ? "aple" : "apple " + r })]);
            host.Spelling = new SlowSpelling(words);
            panel.AgainCommand.Execute(null);
            await Until(() => Shell.Busy is not null, "the window tells how far it is");
            Shell.StopCommand!.Execute(null);
            await Until(() => Shell.Busy is null, "stopped");
            await Settle(100);
            Check(panel is { IsOver: true, HasWord: false } && panel.Result != Loc.Get("Spell_Done") && panel.AgainText == Loc.Get("Spell_Continue"), "it is not done: " + panel.Result);
            host.Spelling = words;
            panel.AgainCommand.Execute(null);
            await Until(() => panel.HasWord, "it goes on");
            Same("aple", panel.Word, "to the last row");
            Book.ClosePanel();
        }
        finally
        {
            host.Spelling = windows;
            Book.SheetsModule.ChangeSettings(s => s.KnownWords.Clear());
        }
    }

    /// <summary>One that takes its time.</summary>
    private sealed class SlowSpelling(Matrix.Shell.ISpelling words) : Matrix.Shell.ISpelling
    {
        public bool Knows(string language) => words.Knows(language);

        public IReadOnlyList<(int Start, int Length)> Check(string language, string text)
        {
            Thread.Sleep(2);
            return words.Check(language, text);
        }

        public IReadOnlyList<string> Suggest(string language, string word) => words.Suggest(language, word);
    }

    /// <summary>The new panels in every theme and with very large letters.</summary>
    private async Task WordLooks()
    {
        var windows = host.Spelling;
        var words = new Matrix.Shell.TestSpelling();
        words.Words["hu-HU"] = [.. "alma almák almás körte és szép".Split(' ')];
        host.Spelling = words;
        await NewBook();
        Fill("A1", ["Név", "Vezetéknév"], ["Kovács János", "Kovács"], ["Nagy Éva"], ["Tóth Anna Mária"], ["almma"]);
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            Go("D3");
            Book.AddShape("wedgeRoundRectCallout", "Szia, nagyi!", new ShapeDress());
            Book.ShapeCommand.Execute(null);
            await Settle(200);
            await Shot($"looks-shape-{name}");
            await Shot($"looks-shape-{name}-whole", WholePanel);
            Book.ClosePanel();
            Book.DeletePictureCommand.Execute(null);
            Book.ShapeCommand.Execute(null);
            await Settle(200);
            await Shot($"looks-shape-new-{name}", WholePanel);
            Go("B2");
            Book.FlashPanelCommand.Execute(null);
            await Settle(200);
            await Shot($"looks-flash-{name}", WholePanel);
            Book.OwnListsCommand.Execute(null);
            await Settle(200);
            await Shot($"looks-lists-{name}", WholePanel);
            Go("A5");
            Book.SpellingCommand.Execute(null);
            await Settle(300);
            await Shot($"looks-spelling-{name}", WholePanel);
            Check(View.SidePanel.IsVisible && Book.Panel is SpellingPanel, name);
            Book.ClosePanel();
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        Loc.Instance.SetLanguage("en");
        Book.SpellingCommand.Execute(null);
        await Settle(300);
        await Shot("looks-spelling-english", WholePanel);
        Go("B2");
        Book.FlashPanelCommand.Execute(null);
        await Settle(200);
        Check(((FlashPanel)Book.Panel!).Rule!.Contains("first word", StringComparison.Ordinal), ((FlashPanel)Book.Panel!).Rule!);
        await Shot("looks-flash-english", WholePanel);
        Loc.Instance.SetLanguage("hu");
        await Settle(200);
        Check(((FlashPanel)Book.Panel!).Rule!.Contains("első szava", StringComparison.Ordinal), ((FlashPanel)Book.Panel!).Rule!);
        Book.ClosePanel();
        host.Spelling = windows;
    }
}
