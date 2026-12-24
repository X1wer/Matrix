// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Matrix.Common.Files;
using Matrix.Common.Settings;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Notes, links, pictures, what other programs put on the clipboard, and single cells put in and taken out.</summary>
internal sealed partial class UiTest
{
    private TestOpener Opener => (TestOpener)host.Opener;

    private Point MiddleOf(string cell)
    {
        A1.TryRange(cell, out var a);
        var r = View.Grid.RectOf(a.Row1, a.Col1)!.Value;
        return new Point(r.Left + (r.Width / 2), r.Top + (r.Height / 2));
    }

    private void Click(Point p, ModifierKeys keys = ModifierKeys.None, int clicks = 1)
    {
        View.Grid.Press(p, false, clicks, keys);
        View.Grid.Release(p);
    }

    private void DragFromTo(Point from, Point to)
    {
        View.Grid.Press(from, false, 1, ModifierKeys.None);
        View.Grid.Move(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2));
        View.Grid.Move(to);
        View.Grid.Release(to);
    }

    private async Task<string> CardAt(string cell)
    {
        A1.TryRange(cell, out var a);
        View.Grid.Hover(null);
        View.Grid.Hover(a.TopLeft);
        await Settle(520);
        // On a busy computer the card may take a little longer.
        for (var i = 0; i < 20 && View.Grid.Card.Length == 0; i++)
        {
            await Settle(100);
        }
        return View.Grid.Card;
    }

    private static byte[] MakePicture(int width, int height, Color color)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, width, height));
            dc.DrawEllipse(Brushes.White, null, new Point(width / 2.0, height / 2.0), width / 4.0, height / 4.0);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = new MemoryStream();
        encoder.Save(file);
        return file.ToArray();
    }

    private async Task Notes()
    {
        await NewBook();
        Fill("A1", ["Név", "Összeg"], ["Kati", "1200"], ["Pista", "3400"], ["Összesen", "=SZUM(B2:B3)"]);
        Go("B2");
        View.Grid.Press(Key.F2, ModifierKeys.Shift);
        await Settle(200);
        Check(Book.Panel is NotePanel, "Shift+F2 opens the note");
        var panel = (NotePanel)Book.Panel!;
        var box = All<TextBox>(View).FirstOrDefault(t => t.IsVisible && t.MaxLength == 32000);
        Check(box is { IsKeyboardFocusWithin: true } || !_window.IsActive, "one can write at once");
        box!.Text = "Ezt még ellenőrizni kell.\r\nKati szerint 1300 volt.";
        await Settle();
        Check(Sheet.Notes.IsEmpty, "nothing is written while typing");
        Go("B3");
        await Settle();
        Same("Ezt még ellenőrizni kell.\nKati szerint 1300 volt.", Sheet.Notes.At(1, 1)?.Body.Replace("\r\n", "\n"), "the note is kept when another cell is chosen");
        Same("", panel.Text, "the panel shows the new cell");
        panel.Text = "Második jegyzet";
        Book.ClosePanel();
        Same("Második jegyzet", Sheet.Notes.At(2, 1)?.Body, "and when the panel is closed");
        Same(2, Sheet.Notes.Count, "two notes");
        Shell.UndoCommand.Execute(null);
        Same(1, Sheet.Notes.Count, "each is one step");
        Shell.RedoCommand.Execute(null);
        Same("Ezt még ellenőrizni kell.\nKati szerint 1300 volt.", (await CardAt("B2")).Replace("\r\n", "\n"), "the note is shown under the mouse");
        await Shot("note-under-mouse");
        View.Grid.Hover(null);
        Same("", View.Grid.Card, "and goes away");
        Go("A1");
        Book.NextNoteCommand.Execute(1);
        Same("B2", Book.Place.Active.ToString(), "to the next note");
        Check(Book.SpokenPlace.Contains("ellenőrizni", StringComparison.Ordinal), "the screen reader says the note: " + Book.SpokenPlace);
        Book.NextNoteCommand.Execute(1);
        Book.NextNoteCommand.Execute(1);
        Same("B2", Book.Place.Active.ToString(), "round and round");
        Book.NoteCommand.Execute(null);
        await Settle();
        panel = (NotePanel)Book.Panel!;
        Check(panel.HasNote && panel.Text.StartsWith("Ezt még", StringComparison.Ordinal), "the panel shows the note there is");
        box = All<TextBox>(View).First(t => t.IsVisible && t.MaxLength == 32000);
        Check(box.SelectionLength == 0 && box.CaretIndex == box.Text.Length, "one goes on writing at its end, nothing is overwritten");
        await Shot("note-panel");
        panel.Text = "Rendben van, 1300.";
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(panel.Text.StartsWith("Ezt még", StringComparison.Ordinal) && Sheet.Notes.At(1, 1)!.Body.StartsWith("Ezt még", StringComparison.Ordinal), "undo while writing takes back what was written");
        Shell.RedoCommand.Execute(null);
        Same("Rendben van, 1300.", panel.Text, "redo brings it again");
        panel.DeleteCommand.Execute(null);
        Check(Sheet.Notes.At(1, 1) is null && !panel.HasNote && panel.Text.Length == 0, "deleted");
        Shell.UndoCommand.Execute(null);
        Same("Rendben van, 1300.", panel.Text, "and back");
        panel.Text = "";
        Go("A1");
        Check(Sheet.Notes.At(1, 1) is null, "an emptied note is gone");
        panel.Text = "Lapváltás közben";
        Book.AddSheetCommand.Execute(null);
        await Settle();
        Same("Lapváltás közben", Book.Book.Sheets[0].Notes.At(0, 0)?.Body, "written before another sheet is shown");
        Check(Book.Sheet.Notes.IsEmpty, "and not on the new sheet");
        Book.ClosePanel();
    }

    private async Task Links()
    {
        await NewBook();
        Fill("A1", ["Honlap"], ["Másik lap"], ["Levél"], ["42"]);
        Book.AddSheetCommand.Execute(null);
        var second = Sheet.Name;
        Book.Show(Book.Book.Sheets[0]);
        Go("A1");
        View.Grid.Press(Key.K, ModifierKeys.Control);
        await Settle(200);
        Check(Book.Panel is LinkPanel, "Ctrl+K opens the link");
        var panel = (LinkPanel)Book.Panel!;
        Same("Honlap", panel.Text, "the text of the cell is there");
        foreach (var bad in (string[])["", "javascript:alert(1)", "file:///C:/Windows/System32/calc.exe", @"\\server\share\x.exe", @"C:\Windows\System32\calc.exe", "ms-settings:", "nem cím", "https://bank.pelda@gonosz.pelda/"])
        {
            panel.Address = bad;
            panel.SaveCommand.Execute(null);
            Check(panel.Problem is { Length: > 0 } && Sheet.Links.IsEmpty, "refused: " + bad);
        }
        await Shot("link-wrong");
        panel.Address = "www.pelda.hu/ajánlat?x=1&y=2";
        panel.Text = "Az ajánlat";
        panel.SaveCommand.Execute(null);
        await Settle();
        Same("Az ajánlat", Shown("A1"), "the text has changed");
        Check(Sheet.Links.At(0, 0)?.Target.StartsWith("https://www.pelda.hu/aj", StringComparison.Ordinal) == true, "the link is there: " + Sheet.Links.At(0, 0)?.Target);
        Go("A2");
        await Settle();
        panel.Kind = panel.Kinds[1];
        panel.Target = panel.Targets.First(t => t.Value == second);
        panel.Cell = "zz";
        panel.SaveCommand.Execute(null);
        Check(panel.Problem is { Length: > 0 }, "a wrong cell is told");
        panel.Cell = "c5";
        await Shot("link-panel");
        panel.SaveCommand.Execute(null);
        Same(second + "!C5", Sheet.Links.At(1, 0)?.Place, "a link inside");
        Go("A3");
        panel.Kind = panel.Kinds[0];
        panel.Address = "nagyi@pelda.hu";
        panel.SaveCommand.Execute(null);
        Same("mailto:nagyi@pelda.hu", Sheet.Links.At(2, 0)?.Target, "an address for letters");
        Go("A4");
        Check(panel.HasText is false, "the text of a number is left alone");
        Book.ClosePanel();
        await Settle(150);
        // Following.
        Go("B1");
        Click(MiddleOf("A2"), ModifierKeys.Control);
        await Settle(150);
        Same($"{second}!C5", $"{Sheet.Name}!{Book.Place.Active}", "Ctrl+click goes to the place");
        Check(!Shell.HasDialog && Opener.Opened.Count == 0, "without asking or leaving the program");
        Book.Show(Book.Book.Sheets[0]);
        await Settle(150);
        Check((await CardAt("A1")).Contains("https://www.pelda.hu/", StringComparison.Ordinal), "the whole address is shown under the mouse: " + View.Grid.Card.Replace('\n', '|'));
        await Shot("link-under-mouse");
        View.Grid.Hover(null);
        Click(MiddleOf("A1"));
        Check(!Shell.HasDialog, "a plain click only selects");
        Click(MiddleOf("A1"), ModifierKeys.Control);
        await Settle(150);
        Check(Shell.Dialog?.Text.Contains("https://www.pelda.hu/aj", StringComparison.Ordinal) == true && Shell.Dialog.Text.EndsWith(" www.pelda.hu", StringComparison.Ordinal), "the address is shown and asked about");
        await Shot("link-question");
        await Answer(-1);
        Same(0, Opener.Opened.Count, "closed: nothing is opened");
        Click(MiddleOf("A1"), ModifierKeys.Control);
        await Answer(0);
        await Settle();
        Check(Opener.Opened is [var one] && one.StartsWith("https://www.pelda.hu/", StringComparison.Ordinal), "opened after a yes");
        Go("A3");
        Book.OpenLinkCommand.Execute(null);
        await Answer(0);
        Check(Opener.Opened is [_, "mailto:nagyi@pelda.hu"], "the letter as well");
        Go("A1");
        Book.LinkCommand.Execute(null);
        await Settle();
        panel = (LinkPanel)Book.Panel!;
        Check(panel.HasLink && panel.Address.StartsWith("https://www.pelda.hu/", StringComparison.Ordinal), "the panel shows the link: " + panel.Address);
        panel.DeleteCommand.Execute(null);
        Check(Sheet.Links.At(0, 0) is null && Shown("A1") == "Az ajánlat" && !panel.HasLink, "deleted, the text stays");
        Shell.UndoCommand.Execute(null);
        Check(panel.HasLink, "and back");
        Go("B4");
        Type("=HIPERHIVATKOZÁS(\"https://pelda.hu/\";\"képlettel\")");
        Go("B4");
        await Settle();
        Check(panel.IsFormula && panel.Leads == "https://pelda.hu/", "a link made by a formula is known");
        Book.ClosePanel();
    }

    /// <summary>What is in the file of the unit tests: every kind of note, and links that must not start anything.</summary>
    private async Task Strange()
    {
        var source = Path.Combine(host.Paths.DataDir, "sample.xlsx");
        if (!File.Exists(source))
        {
            Check(false, "sample.xlsx is there");
            return;
        }
        var path = Path.Combine(OutDir, "notes.xlsx");
        File.Copy(source, path, true);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(400);
        var sheet = Book.Book.Sheets.First(s => !s.Notes.IsEmpty);
        Book.Show(sheet);
        await Settle(200);
        Opener.Opened.Clear();
        foreach (var cell in (string[])["A11", "A12", "A13"])
        {
            Go(cell);
            View.Grid.BringIntoView();
            Book.OpenLinkCommand.Execute(null);
            await Settle(100);
            Check(Shell.Dialog is { Choices.Count: 0 } d && d.Text.Contains(Book.CurrentLink!.Target.Split('/', '\\')[^1], StringComparison.Ordinal), $"not opened, but told where it leads: {Book.CurrentLink?.Target}");
            if (cell == "A12")
            {
                await Shot("link-refused");
            }
            await Answer(-1);
        }
        Same(0, Opener.Opened.Count, "nothing has been started");
        Go("A10");
        Book.OpenLinkCommand.Execute(null);
        await Settle(150);
        Same("Adatok!B2", $"{Book.Sheet.Name}!{Book.Place.Active}", "the link inside leads to its place");
        Book.Show(sheet);
        await Settle(150);
        var talk = await CardAt("B5");
        Check(talk.Contains("Kérdés", StringComparison.Ordinal) && talk.Contains("Válasz", StringComparison.Ordinal) && talk.Contains("Minta", StringComparison.Ordinal) && !talk.Contains("Threaded", StringComparison.Ordinal), "a conversation is shown: " + talk.Replace('\n', '|'));
        await Shot("conversation");
        View.Grid.Hover(null);
        Go("B5");
        Book.NoteCommand.Execute(null);
        await Settle(200);
        Check(Book.Panel is NotePanel { IsThread: true, Remarks.Count: 2 }, "and can be read in the panel");
        await Shot("conversation-panel");
        Go("A4");
        await Settle();
        ((NotePanel)Book.Panel!).Text = "Átírva";
        Shell.SaveCommand.Execute(null);
        for (var i = 0; i < 60 && Book.Book.History.IsDirty; i++)
        {
            if (Shell.HasDialog)
            {
                Shell.Dialog!.Choices[^1].Command.Execute(null);
            }
            await Task.Delay(50);
        }
        Check(!Book.Book.History.IsDirty, "saved with the panel open");
        await Shell.OpenAsync(path);
        await Settle(400);
        Same("Átírva", Book.Book.Sheets.First(s => !s.Notes.IsEmpty).Notes.At(3, 0)?.Body, "what was being written is in the file");
        Book.ClosePanel();
    }

    private async Task Foreign()
    {
        await NewBook();
        Fill("A1", ["Termék", "Ár"], ["Alma", "1250,5"], ["Körte", "=B2*2"]);
        Go("A1:B1");
        Book.BoldCommand.Execute(null);
        Book.FillColorCommand.Execute(0xFFE699);
        Go("A1:B3");
        Book.CopyCommand.Execute(null);
        var html = ClipboardHtml.Read(host.Clipboard.GetHtml()!);
        Check(html?.Contains("<table", StringComparison.Ordinal) == true && System.Net.WebUtility.HtmlDecode(html).Contains("Körte", StringComparison.Ordinal), "copied with its formats for other programs");
        // The real clipboard of whoever sits at the machine is left alone: only the package that would lie on it is looked at.
        var package = new DataObject((object)WindowsClipboard.DataOf(host.Clipboard.GetText()!, host.Clipboard.GetHtml()));
        Same(html, ClipboardHtml.Read(WindowsClipboard.HtmlOf(package)!), "and it comes out of the package of Windows unharmed");
        Same(host.Clipboard.GetText(), WindowsClipboard.TextOf(package), "with its text");
        var number = host.Clipboard.Number;
        host.Clipboard.Set("más", ClipboardHtml.Write("<table><tr><td style=\"font-weight:bold;color:#C00000\">Név</td><td>Pont</td></tr><tr><td>Éva</td><td>12,5</td></tr><tr><td colspan=2>=1+1<script>x</script><img src=\"https://pelda.hu/x.png\"></td></tr></table>"));
        Check(host.Clipboard.Number != number, "another program has copied something");
        Go("D1");
        Book.PasteCommand.Execute(null);
        await Settle();
        Same("Név|Pont|Éva|12,5", $"{Shown("D1")}|{Shown("E1")}|{Shown("D2")}|{Shown("E2")}", "a table of a web page is spread over cells");
        Check(Sheet.BaseLook(0, 3) is { Bold: true, Color: { R: 0xC0, G: 0, B: 0 } }, "with its simple formats");
        Check(Sheet.ValueAt(1, 4).IsNumber, "numbers are numbers");
        Check(Sheet.Cells.Get(2, 3)?.Formula is null && Shown("D3").StartsWith("=1+1", StringComparison.Ordinal) && Sheet.MergeAt(2, 3) is not null, "formulas of strangers stay text: " + Shown("D3"));
        Same("D1:E3", A1.Range(Book.Place.Area), "what was pasted is selected");
        await Shot("pasted-table");
        Go("D6");
        Book.PasteValuesCommand.Execute(null);
        Same("más", Shown("D6"), "only the values: the plain text");
        // A picture.
        host.Clipboard.SetPicture(MakePicture(300, 200, Colors.SteelBlue));
        Go("D8");
        Book.PasteCommand.Execute(null);
        await Settle(200);
        Same(1, Book.PicturesOf(Sheet).Count, "a picture is on the sheet");
        Check(Book.ChosenPicture is not null, "and chosen");
        await Shot("pasted-picture");
    }

    private async Task Pictures()
    {
        await NewBook();
        Fill("A1", ["1", "2", "3"], ["4", "5", "6"]);
        var file = Path.Combine(OutDir, "minta.png");
        File.WriteAllBytes(file, MakePicture(320, 200, Colors.SeaGreen));
        Go("B4");
        _picker.Answers.Enqueue(file);
        Book.AddPictureCommand.Execute(null);
        await Settle(250);
        Check(Book.ChosenPicture is not null, "a picture from a file");
        PictureInfo Chosen() => Book.ChosenPicture!;
        var room = View.Grid.Room;
        var start = room.RectOf(Chosen().Drawing);
        Check(Math.Abs(start.Width - 320) < 1 && Math.Abs(start.Height - 200) < 1 && start.TopLeft == room.At(3, 1), $"in its own size at the cell: {start}");
        await Shot("picture-chosen");
        // Moved and sized with the mouse.
        var seen = View.Grid.RectOf(Chosen())!.Value;
        var middle = new Point(seen.Left + (seen.Width / 2), seen.Top + (seen.Height / 2));
        View.Grid.Press(middle, false, 1, ModifierKeys.None);
        View.Grid.Move(middle + new Vector(40, 20));
        View.Grid.Move(middle + new Vector(90, 45));
        await Shot("picture-moving");
        View.Grid.Release(middle + new Vector(90, 45));
        await Settle();
        var moved = View.Grid.Room.RectOf(Chosen().Drawing);
        Check(Math.Abs(moved.X - start.X - 90) < 1.5 && Math.Abs(moved.Y - start.Y - 45) < 1.5 && Math.Abs(moved.Width - start.Width) < 1.5, $"moved: {start} -> {moved}");
        seen = View.Grid.RectOf(Chosen())!.Value;
        DragFromTo(seen.BottomRight, seen.BottomRight + new Vector(-160, -20));
        await Settle();
        var sized = View.Grid.Room.RectOf(Chosen().Drawing);
        Check(sized.Width < moved.Width - 20 && Math.Abs((sized.Width / sized.Height) - (moved.Width / moved.Height)) < 0.03 && Math.Abs(sized.X - moved.X) < 1.5, $"smaller, in the same shape: {moved} -> {sized}");
        seen = View.Grid.RectOf(Chosen())!.Value;
        DragFromTo(seen.TopLeft, seen.TopLeft + new Vector(-40, -30));
        await Settle();
        var larger = View.Grid.Room.RectOf(Chosen().Drawing);
        Check(larger.Width > sized.Width + 20 && Math.Abs(larger.Right - sized.Right) < 1.5 && Math.Abs(larger.Bottom - sized.Bottom) < 1.5, $"the other corner stays: {sized} -> {larger}");
        // By keyboard.
        View.Grid.Press(Key.Right, ModifierKeys.None);
        View.Grid.Press(Key.Down, ModifierKeys.Control);
        var pushed = View.Grid.Room.RectOf(Chosen().Drawing);
        Check(Math.Abs(pushed.X - larger.X - 10) < 1.5 && Math.Abs(pushed.Y - larger.Y - 1) < 1.5, "pushed with the arrows");
        Same("B4", Book.Place.Active.ToString(), "the cell has stayed");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Check(Math.Abs(View.Grid.Room.RectOf(Chosen().Drawing).X - larger.X) < 0.6, "each is one step to be undone");
        // The panel.
        View.Grid.Press(Key.Enter, ModifierKeys.None);
        await Settle(200);
        var panel = Book.Panel as PicturesPanel;
        Check(panel is { Items.Count: 1, HasSelected: true, CanChange: true }, "Enter opens the panel of the pictures");
        panel!.Description = "Zöld kép egy fehér körrel";
        panel.SizeCommand.Execute(1);
        await Settle();
        await Shot("picture-panel");
        Book.ClosePanel();
        Same("Zöld kép egy fehér körrel", Chosen().Drawing.Description, "the description is kept");
        // Copied, cut, deleted.
        View.Grid.Press(Key.C, ModifierKeys.Control);
        Check(host.Clipboard.GetPicture() is { Length: > 100 }, "copied as a picture");
        View.Grid.Press(Key.Escape, ModifierKeys.None);
        Check(Book.ChosenPicture is null, "Escape lets it go");
        Go("F15");
        Book.PasteCommand.Execute(null);
        await Settle();
        Same(2, Book.PicturesOf(Sheet).Count, "a copy");
        View.Grid.Press(Key.Tab, ModifierKeys.None);
        Same(0, Chosen().Drawing.Index, "Tab goes to the other one");
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        Same(1, Book.PicturesOf(Sheet).Count, "deleted");
        Same("1", Shown("A1"), "and no cell");
        Shell.UndoCommand.Execute(null);
        Same(2, Book.PicturesOf(Sheet).Count, "back again");
        Click(MiddleOf("A1"));
        Check(Book.ChosenPicture is null, "a click on a cell lets the picture go");
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Go("A2");
        Check(Book.ChosenPicture is null, "so does going to another cell");
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Type("77");
        Go("A2");
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        Same("|2", $"{Shown("A2")}|{Book.PicturesOf(Sheet).Count}", "and after typing Delete is for the cell again");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[1]);
        Book.CutCommand.Execute(null);
        Same("1|True", $"{Book.PicturesOf(Sheet).Count}|{host.Clipboard.GetPicture() is not null}", "the button cuts the picture");
        Shell.UndoCommand.Execute(null);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Book.PicturesCommand.Execute(null);
        await Settle(150);
        ((PicturesPanel)Book.Panel!).Description = "Zöld kép egy fehér körrel!";
        Click(MiddleOf("A1"));
        Same("Zöld kép egy fehér körrel!", Book.PicturesOf(Sheet)[0].Drawing.Description, "what was typed about a picture is kept when one clicks elsewhere");
        Shell.UndoCommand.Execute(null);
        Book.ClosePanel();
        await Settle();
        // At another zoom the picture goes where it is dropped.
        Book.Zoom = 2;
        await Settle(200);
        Go("A1");
        View.Grid.ScrollTo(0, 0);
        await Settle(150);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        seen = View.Grid.RectOf(Chosen())!.Value;
        var was = View.Grid.Room.RectOf(Chosen().Drawing);
        var hold = new Point(seen.Left + 30, seen.Top + 30);
        DragFromTo(hold, hold + new Vector(60, 40));
        await Settle();
        var now = View.Grid.Room.RectOf(Chosen().Drawing);
        Check(Math.Abs(now.X - was.X - 30) < 1.5 && Math.Abs(now.Y - was.Y - 20) < 1.5 && Math.Abs(now.Width - was.Width) < 1.5, $"moved at 200 %: {was} -> {now}");
        await Shot("picture-200");
        Book.Zoom = 1;
        // In the file.
        var path = Path.Combine(OutDir, "pictures.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => !Book.Book.History.IsDirty && File.Exists(path), "saved");
        await Shell.OpenAsync(path);
        await Settle(400);
        Check(Book.PicturesOf(Sheet) is { Count: 2 } both && both[0].Drawing.Description == "Zöld kép egy fehér körrel" && both.All(p => p.Image is not null), "both are in the file");
    }

    private async Task Pieces()
    {
        await NewBook();
        Fill("A1", ["a", "1", "x"], ["b", "2", "y"], ["c", "3", "z"], ["", "=SZUM(B1:B3)", ""]);
        Go("B2");
        Book.InsertCellsCommand.Execute(true);
        Same("|2|3|6", $"{Shown("B2")}|{Shown("B3")}|{Shown("B4")}|{Shown("B5")}", "the cells below have moved down, and the sum with them");
        Same("b|y", $"{Shown("A2")}|{Shown("C2")}", "the others have stayed");
        Go("A3");
        Book.InsertCellsCommand.Execute(false);
        Same("|c|2|z", $"{Shown("A3")}|{Shown("B3")}|{Shown("C3")}|{Shown("D3")}", "moved to the right");
        Shell.UndoCommand.Execute(null);
        Go("B2");
        Book.DeleteCellsCommand.Execute(true);
        Same("2|3|6", $"{Shown("B2")}|{Shown("B3")}|{Shown("B4")}", "deleted, the others have come up");
        Go("A1:A3");
        Book.DeleteCellsCommand.Execute(false);
        Same("1|x", $"{Shown("A1")}|{Shown("B1")}", "come to the left");
        Shell.UndoCommand.Execute(null);
        Fill("E1", ["Név", "Pont"], ["Kati", "5"], ["Pista", "6"]);
        Go("E2");
        Book.TableCommand.Execute(null);
        await Settle(200);
        Same(1, Book.Book.Tables.Count(), "a table beside them");
        Book.ClosePanel();
        Go("E2");
        Book.InsertCellsCommand.Execute(true);
        await Settle();
        Check(Shell.Toast is { Length: > 0 } && Shown("E2") == "Kati", "a table does not fall apart: " + Shell.Toast);
    }

    private async Task ObjectLooks()
    {
        await NewBook();
        Fill("A1", ["Név", "Honlap"], ["Kati", "pelda.hu"], ["Pista", ""]);
        Book.Book.History.Run("test", () =>
        {
            Book.Editor.SetNote(Sheet, new CellPos(1, 0), "Telefonszáma megváltozott, januártól a másikon érhető el.");
            Book.Editor.SetLink(Sheet, new CellPos(1, 1), global::Matrix.Sheets.Editing.LinkTarget.FromTyped("pelda.hu")!, null);
        }, null);
        host.Clipboard.SetPicture(MakePicture(260, 160, Colors.IndianRed));
        Go("C2");
        Book.PasteCommand.Execute(null);
        View.Ribbon.Show(1, remember: false);
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            await Settle(300);
            Check(View.Grid.IsDrawn, $"nothing is left undrawn after another theme ({name})");
            Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
            await CardAt("A2");
            await Shot("objects-" + name);
            Check(View.Grid.CardBox is { ActualHeight: > 20 } card && card.TranslatePoint(new Point(card.ActualWidth, card.ActualHeight), View.Grid) is var end && end.X <= View.Grid.ActualWidth + 1 && end.Y <= View.Grid.ActualHeight + 1, $"the note fits ({name})");
            View.Grid.Hover(null);
            foreach (var (command, at, what) in new (ICommand, string, string)[] { (Book.NoteCommand, "A2", "note"), (Book.LinkCommand, "B2", "link"), (Book.PicturesCommand, "C5", "pictures") })
            {
                Go(at);
                command.Execute(null);
                await Settle(200);
                await Shot($"panel-{what}-{name}");
                Book.ClosePanel();
            }
        }
        Go("B2");
        _ = Book.FollowLinkAsync();
        await Settle(200);
        await Shot("link-question-dark-250");
        await Answer(-1);
        View.Ribbon.Show(1);
        await Shot("ribbon-insert-250");
        View.Ribbon.FoldAgain();
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        View.Ribbon.Show(1, remember: false);
        await Settle(200);
        var nameless = All<ButtonBase>(View).Where(b => b.IsVisible && b is not RepeatButton && string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(b)) && !All<TextBlock>(b).Any(t => t.Text.Length > 0)).ToList();
        Same(0, nameless.Count, "every button of the new page has a name");
        View.Ribbon.Show(0, remember: false);
    }
}
