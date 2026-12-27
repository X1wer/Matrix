// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;

namespace Matrix.App;

/// <summary>What the review before 0.3.0 has found in the window: things that went wrong only when two of them came together.</summary>
internal sealed partial class UiTest
{
    private async Task Review()
    {
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { StylesForTheirCells, PullingCalledOff, PicturesAsTheyAre, KeyboardInPanels, CutAndChanged, TextFileWarnings, SpellingAndRules, PaperWithoutEnd };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    /// <summary>A key as the window gets it: first whatever stands around the sheet hears of it.</summary>
    private bool Key_(Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(_window)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        View.Grid.RaiseEvent(e);
        return e.Handled || View.Grid.Press(key, ModifierKeys.None);
    }

    private async Task StylesForTheirCells()
    {
        await NewBook();
        Fill("A1", ["Cím", ""], ["a", "b"], ["Összesen", "7"]);
        Go("A1");
        Book.StylesCommand.Execute(null);
        await Settle(200);
        var panel = (StylesPanel)Book.Panel!;
        void Choose(string name) => panel.Rows.First(r => r.Tiles.Any(t => t.Text == name)).Chosen = panel.Rows.SelectMany(r => r.Tiles).First(t => t.Text == name);
        CellStyle LookOf(string cell) => A1.TryCell(cell, out var r, out var c) ? Book.Book.Styles[Sheet.StyleAt(r, c)] : throw new ArgumentException(cell);
        Choose("Címsor 1");
        Go("A3:B3");
        await Settle();
        Choose("Összesen");
        Go("B2");
        await Settle();
        Choose("Jó");
        await Settle();
        Check(LookOf("A1") is { FontSize: 15, Bold: true } && LookOf("A3").Bold && LookOf("B3").Top.Visible && LookOf("B2").Fill is not null, "every range keeps the style it was given");
        // Trying one after the other on the same cells is still one step.
        var before = Book.Book.History.Position;
        Go("B1");
        await Settle();
        Choose("Rossz");
        Choose("Semleges");
        Shell.UndoCommand.Execute(null);
        Same((before, true), (Book.Book.History.Position, LookOf("B1").Fill is null), "trying several on one cell is one step");
        // The same place on another sheet is another place.
        Go("A1");
        Choose("Jó");
        Book.AddSheetCommand.Execute(null);
        await Settle(200);
        Go("A1");
        Choose("Rossz");
        Check(Book.Book.Sheets[0].StyleAt(0, 0) != 0 && Book.Book.Styles[Book.Book.Sheets[0].StyleAt(0, 0)].Fill is not null, "nor is anything taken back on another sheet");
        Book.ClosePanel();
    }

    private async Task PullingCalledOff()
    {
        await NewBook();
        Fill("B2", ["1", "2"], ["3", "4"]);
        Book.FindCommand.Execute(null);
        await Settle(200);
        var grid = View.Grid;
        Go("B2:C3");
        await Settle();
        var at = grid.RectOf(1, 1)!.Value;
        Point Of(int row, int col) => grid.RectOf(row, col) is { } r ? new Point(r.Left + 9, r.Top + 3) : default;
        var hold = new Point(at.Left + 9, at.Top);
        grid.Press(hold, false, 1, ModifierKeys.None);
        grid.Move(Of(8, 1));
        Check(Key_(Key.Escape) && Book.Panel is FindPanel, "with a panel open, Escape calls off the pulling and leaves the panel");
        grid.Release(Of(8, 1));
        await Settle();
        Same("1|4||B2:C3", $"{Shown("B2")}|{Shown("C3")}|{Shown("B9")}|{A1.Range(Book.Place.Area)}", "and the cells stay where they are");
        Key_(Key.Escape);
        await Settle();
        Check(Book.Panel is null, "Escape once more closes the panel");

        // Keys in the middle of it do not lead away from what has been taken hold of.
        Book.AddSheetCommand.Execute(null);
        await Settle(200);
        Fill("B2", ["9"]);
        Book.Show(Book.Book.Sheets[0]);
        Go("B2:C3");
        await Settle();
        grid.Press(hold, false, 1, ModifierKeys.None);
        grid.Move(Of(8, 1));
        grid.Press(Key.PageDown, ModifierKeys.Control);
        grid.Press(Key.Down, ModifierKeys.None);
        Same((Book.Book.Sheets[0], "B2:C3"), (Sheet, A1.Range(Book.Place.Area)), "no other sheet and no other cell meanwhile");
        grid.Release(Of(8, 1));
        await Settle();
        Same("1|4|9", $"{Shown("B9")}|{Shown("C10")}|{Book.Book.Sheets[1].ValueAt(1, 1).Number}", "what was taken hold of has moved");

        // The end of a line, and then another picture.
        await NewBook();
        Go("B3");
        Book.AddShape("line", "", new ShapeDress { Width = 2.25 });
        await Settle();
        Go("F3");
        Book.AddShape("rect", "Doboz", new ShapeDress());
        await Settle();
        Book.ClosePanel();
        var box = Sheet_(1);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        var line = grid.RectOf(TheShape)!.Value;
        grid.Press(line.BottomRight, false, 1, ModifierKeys.None);
        grid.Move(line.BottomRight + new Vector(30, 60));
        grid.Press(Key.Escape, ModifierKeys.None);
        grid.Release(line.BottomRight + new Vector(30, 60));
        await Settle();
        var step = Book.Book.History.Position;
        var other = grid.RectOf(Book.PicturesOf(Sheet)[1])!.Value;
        Click(new Point(other.Left + (other.Width / 2), other.Top + (other.Height / 2)));
        await Settle();
        Same((step, box), (Book.Book.History.Position, Sheet_(1)), "a click on another shape after that changes nothing");

        Rect Sheet_(int i) => View.Grid.Room.RectOf(Book.PicturesOf(Sheet)[i].Drawing);
    }

    private async Task PicturesAsTheyAre()
    {
        await NewBook();
        // Red on the left, blue on the right.
        var half = BitmapSource.Create(120, 60, 96, 96, PixelFormats.Bgr24, null, Enumerable.Range(0, 120 * 60).SelectMany(i => i % 120 < 60 ? (byte[])[0, 0, 255] : [255, 0, 0]).ToArray(), 360);
        var file = Path.Combine(OutDir, "felfel.png");
        using (var s = File.Create(file))
        {
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(half) } };
            png.Save(s);
        }
        Go("C4");
        _picker.Answers.Enqueue(file);
        Book.AddPictureCommand.Execute(null);
        await Settle(250);
        Book.ClosePanel();
        async Task<string> Seen()
        {
            await Settle(150);
            var p = Book.PicturesOf(Sheet)[0];
            var at = View.Grid.RectOf(p)!.Value;
            var bitmap = new RenderTargetBitmap((int)View.Grid.ActualWidth, (int)View.Grid.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(View.Grid);
            char Of(double x, double y)
            {
                var dot = new byte[4];
                bitmap.CopyPixels(new Int32Rect((int)(at.Left + (at.Width * x)), (int)(at.Top + (at.Height * y)), 1, 1), dot, 4, 0);
                return dot[2] > 150 && dot[0] < 100 ? 'r' : dot[0] > 150 && dot[2] < 100 ? 'b' : '?';
            }
            return $"{Of(0.2, 0.3)}{Of(0.8, 0.3)}{Of(0.2, 0.7)}{Of(0.8, 0.7)}";
        }
        Same("rbrb", await Seen(), "a picture");
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        for (var i = 0; i < 6; i++)
        {
            Book.TurnCommand.Execute(15.0);
        }
        Same("rrbb", await Seen(), "turned by a quarter, its left side is at the top");
        await Shot("picture-turned");
        var pages = WholeBook(Book);
        WritePdf(pages, Path.Combine(OutDir, "elforgatva.pdf"), "Kép");
        var (squares, most) = await Apart(pages, new DrawnPdf(Path.Combine(OutDir, "elforgatva.pdf")), 0, Path.Combine(OutDir, "turned-picture"));
        Check(squares < 1 && most < 110, $"and in the PDF as on paper ({squares:0.0}, {most:0})");
        Check(!(await ShowPaper()).HasMissing, "the page for printing does not say that anything is missing");
        Shell.Back();
        await Settle(150);
        // Scribbles that cross themselves thousands of times, with a soft shadow: a file can say so.
        await Scribble(700, drawn: true);
        await Scribble(20_000, drawn: false);
    }

    private async Task Scribble(int many, bool drawn)
    {
        await NewBook();
        Go("C20");
        Book.AddShape("rect", "", new ShapeDress());
        await Settle();
        Book.ClosePanel();
        var package = Common.Ooxml.OoxmlPackage.Read(XlsxWriter.Write(Book.Book));
        var part = package.PartNames.First(p => p.StartsWith("xl/drawings/drawing", StringComparison.Ordinal));
        var root = package.Xml(part)!;
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var random = new Random(3);
        XElement To(string how) => new(a + how, new XElement(a + "pt", new XAttribute("x", random.Next(100_000)), new XAttribute("y", random.Next(100_000))));
        var shape = root.Descendants().Last(e => e.Name.LocalName == "spPr");
        shape.Element(a + "prstGeom")!.ReplaceWith(new XElement(a + "custGeom", new XElement(a + "avLst"), new XElement(a + "pathLst", new XElement(a + "path", new XAttribute("w", 100_000), new XAttribute("h", 100_000), To("moveTo"), Enumerable.Range(0, many).Select(_ => To("lnTo"))))));
        shape.Add(new XElement(a + "solidFill", new XElement(a + "srgbClr", new XAttribute("val", "FFC000"))), new XElement(a + "ln", new XAttribute("w", 38100), new XAttribute("cmpd", "tri"), new XElement(a + "solidFill", new XElement(a + "srgbClr", new XAttribute("val", "00B050")))),
            new XElement(a + "effectLst", new XElement(a + "outerShdw", new XAttribute("blurRad", 127000), new XAttribute("dist", 50800), new XElement(a + "srgbClr", new XAttribute("val", "000000")))));
        package.Set(part, root);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var path = Path.Combine(OutDir, "firka.xlsx");
        await File.WriteAllBytesAsync(path, package.ToBytes());
        await NewBook();
        clock.Restart();
        await Shell.OpenAsync(path);
        await Settle();
        await Shot("scribble-" + many);
        Check(clock.Elapsed.TotalSeconds < 15 && Book.PicturesOf(Sheet) is [var one] && one.Shape is not null == drawn && Matrix.Sheets.UI.Grid.ShapePainter.Failures == 0, $"a scribble of {many} strokes with a shadow does not stop the window ({clock.ElapsedMilliseconds} ms)");
    }

    /// <summary>The window of a test never has the keyboard of Windows; what would be done about a keyboard that has got lost can be asked for all the same.</summary>
    private async Task KeyboardInPanels()
    {
        await NewBook();
        Fill("A1", ["Név", "Nap", "Összeg"], ["a", "2025.03.01", "1"], ["b", "2026.04.02", "2"], ["c", "2026.05.03", "3"]);
        DependencyObject? Focused() => FocusManager.GetFocusedElement(_window) as DependencyObject;
        bool InPanel() => Focused() is Visual v && View.Side.IsAncestorOf(v);
        Go("A1");
        Book.StylesCommand.Execute(null);
        await Settle(250);
        var styles = (StylesPanel)Book.Panel!;
        var tiles = All<ListBoxItem>(View.Side).Where(i => i.IsVisible).ToList();
        var held = ((StyleTile)tiles[6].Content).Text;
        tiles[6].Focus();
        styles.Rows.First(r => r.Tiles.Any(t => t.Text == held)).Chosen = (StyleTile)tiles[6].Content;
        await Settle(200);
        Check(View.PanelKeys.Restore() && Focused() is ListBoxItem { Content: StyleTile now } && now.Text == held, $"after a style is chosen the keyboard goes on in the list: {held}");

        Go("B1");
        Book.ToggleFilterCommand.Execute(null);
        Book.ShowFilter(0, 1);
        await Settle(250);
        var filter = (FilterPanel)Book.Panel!;
        var open = All<Button>(View.Side).First(b => b.IsVisible && b.Focusable && b.DataContext is FilterItem);
        open.Focus();
        open.Command?.Execute(open.CommandParameter);
        await Settle(200);
        Check(View.PanelKeys.Restore() && InPanel(), "and after a year is opened, in the list of the filter");
        Book.ClosePanel();
        await Settle();
        Check(!View.PanelKeys.Restore(), "a panel that is closed does not take the keyboard back");

        // Enter in a field does what the button under it does.
        Book.ShowFilter(0, 2);
        await Settle(250);
        filter = (FilterPanel)Book.Panel!;
        var fields = All<TextBox>(View.Side).Where(f => f.IsVisible).ToList();
        Check(fields.Count(f => OnEnter.GetCommand(f) == filter.ApplyTopCommand) == 1 && fields.Count(f => OnEnter.GetCommand(f) == filter.ApplyRulesCommand) == 2, "Enter in the field for the ten largest filters by them");
        filter.Count = "2";
        OnEnter.GetCommand(fields.First(f => OnEnter.GetCommand(f) == filter.ApplyTopCommand))!.Execute(null);
        await Settle();
        Same("True|False|False", string.Join('|', Enumerable.Range(1, 3).Select(r => Sheet.Cells.Props(r).Hidden)), "the two largest are left");
        Book.ClosePanel();

        // The colours: one stop, and it is said what gets the colour.
        Go("F2");
        Book.AddShape("rect", "Doboz", new ShapeDress());
        await Settle(250);
        Book.ShapeCommand.Execute(null);
        await Settle(250);
        var names = All<Button>(View.Side).Where(b => b.CommandParameter is int).Select(b => System.Windows.Automation.AutomationProperties.GetName(b)).ToList();
        Check(names.Any(n => n.StartsWith("Kitöltés színe: ", StringComparison.Ordinal)) && names.Any(n => n.StartsWith("A vonal színe: ", StringComparison.Ordinal)) && names.Count == names.Distinct().Count(), $"every colour says what it is for ({names.Count})");
        Book.ClosePanel();
        // The last row of a sheet has nothing below it.
        Fill("B1048576", ["=C1048576", "5"]);
        Go("B1048576");
        Book.TraceCommand.Execute(null);
        await Settle(300);
        Check(Book.Panel is TracePanel, "where a number in the last row comes from");
        Book.ClosePanel();
    }

    private async Task CutAndChanged()
    {
        await NewBook();
        Fill("A1", ["x", "Egy"], ["a", "1"], ["b", "2"]);
        static string TitleOf(PictureInfo p) => string.Concat(p.Chart!.Chart.Title?.Xml.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value) ?? []);
        List<PictureInfo> Charts() => [.. Book.PicturesOf(Sheet).Where(p => p.Chart is not null)];
        void Make()
        {
            Go("A1:B3");
            Book.Do(() => Book.Editor.AddChart(Sheet, new ChartForm(ChartKind.Column), Book.Editor.ChartSourceFor(Sheet, [new Area(0, 0, 2, 1)]), "Cím", new DrawingPlace(new CellPos(1, 4), (0, 0), new CellPos(12, 9), (0, 0), (2_438_400, 190_500), (3_048_000, 2_095_500))));
        }
        Make();
        await Settle(200);
        var first = Charts()[0].Drawing.Name;
        Book.ChoosePicture(Charts()[0]);
        Book.CutCommand.Execute(null);
        // It is changed before it is laid somewhere else.
        Book.Do(() => Book.Editor.SetChartTitle(Sheet, Charts()[0].Drawing, "Új cím"));
        Book.ChoosePicture(null);
        Go("H20");
        await Settle();
        Book.PasteCommand.Execute(null);
        await Settle(200);
        Same("1|Új cím", $"{Charts().Count}|{TitleOf(Charts()[0])}", "a chart that was cut moves as it is now");
        // It is deleted, and another one gets its name.
        Book.ChoosePicture(Charts()[0]);
        Book.CutCommand.Execute(null);
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        await Settle();
        Same(0, Charts().Count, "deleted");
        Make();
        await Settle(200);
        Check(Charts().Count == 1, $"another one with the name {Charts()[0].Drawing.Name} ({first})");
        Book.ChoosePicture(null);
        Go("H20");
        await Settle();
        Book.PasteCommand.Execute(null);
        await Settle(200);
        Same("2|Cím|Új cím", $"{Charts().Count}|{string.Join('|', Charts().Select(TitleOf))}", "the new one stays, the old one is laid beside it");
        // The cells of a copied chart have moved meanwhile.
        Book.ChoosePicture(Charts()[0]);
        Book.CopyCommand.Execute(null);
        Book.ChoosePicture(null);
        Go("A1");
        Book.InsertRowsCommand.Execute(null);
        Go("H40");
        await Settle();
        Book.PasteCommand.Execute(null);
        await Settle(200);
        Check(Charts().Count == 3 && Charts()[^1].Chart!.Chart.Groups[0].Series[0].ValueXml!.ToString().Contains("$B$3:$B$4", StringComparison.Ordinal), "a copy shows the cells where they are now");
        // The same with a shape.
        await NewBook();
        Go("B3");
        Book.AddShape("rect", "Egy", new ShapeDress());
        await Settle(200);
        Book.ClosePanel();
        Book.CutCommand.Execute(null);
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        await Settle();
        Go("B3");
        Book.AddShape("rect", "Kettő", new ShapeDress());
        await Settle(200);
        Book.ClosePanel();
        Book.ChoosePicture(null);
        Go("F9");
        Book.PasteCommand.Execute(null);
        await Settle(200);
        Same("Kettő|Egy", string.Join('|', Book.PicturesOf(Sheet).Select(p => p.Shape?.Part.Text?.Plain)), "a shape that was deleted takes no other one away");
    }

    private async Task TextFileWarnings()
    {
        var path = Path.Combine(OutDir, "lista2.csv");
        async Task Open()
        {
            await NewBook();
            await File.WriteAllTextAsync(path, "a;1\r\nb;2\r\nc;3\r\n", new UTF8Encoding(true));
            await Shell.OpenAsync(path);
            await Settle(250);
        }
        async Task<string?> Asked()
        {
            var saving = Shell.SaveAsync();
            await Settle(250);
            var title = Shell.Dialog?.Title;
            if (Shell.HasDialog)
            {
                Shell.Dialog!.Choices[^1].Command.Execute(null);
            }
            await saving;
            await Settle(150);
            return title;
        }
        await Open();
        Fill("B2", ["5"]);
        Same(null, await Asked(), "a plain change is saved without a question");
        Fill("C2", ["=B2*2"]);
        Same(Loc.Get("Concern_CsvTitle"), await Asked(), "what a text cannot hold is asked about, also after it has been saved once");
        foreach (var (what, change) in new (string, Action)[]
        {
            ("small charts", () => Book.Editor.AddSparks(Sheet, Sheet, new Area(1, 1, 2, 1), new Area(1, 4, 2, 4), new SparkLook(SparkKind.Line))),
            ("a name", () => Book.Editor.DefineName("érték", Sheet, new Area(1, 1, 2, 1))),
            ("letters of one word", () => Book.Editor.SetLetters(Sheet, 1, 0, 0, 1, new StyleChange { Bold = true })),
            ("protection", () => Book.Editor.Protect(Sheet, Permissions.None, null)),
        })
        {
            await Open();
            Fill("A2", ["alma"]);
            Check(Book.Do(change), "there is " + what);
            Same(Loc.Get("Concern_CsvTitle"), await Asked(), $"{what} would be lost, and that is said");
        }
        await Settle();
        Same(null, await Asked(), "once agreed to, it is not asked again");
    }

    private async Task SpellingAndRules()
    {
        var windows = host.Spelling;
        var words = new Matrix.Shell.TestSpelling();
        words.Words["hu-HU"] = [.. "alma körte".Split(' ')];
        host.Spelling = words;
        try
        {
            await NewBook();
            Fill("A1", ["almma"], ["körte"]);
            Book.Do(() => Book.Editor.SetCheck(Sheet, null, [new Area(0, 0, 0, 0)], new CheckDraft(CheckKind.List) { Items = ["almma", "körte"] }));
            Go("A1");
            Book.SpellingCommand.Execute(null);
            await Settle(300);
            var panel = (SpellingPanel)Book.Panel!;
            Same("almma", panel.Word, "a wrong word in a cell with a rule");
            panel.With = "alma";
            panel.FixCommand.Execute(null);
            await Settle(300);
            Check(panel.HasWord && panel.Word == "almma" && Shown("A1") == "almma" && Shell.Toast is { Length: > 0 }, "the rule does not allow the right one: that is said, and the word is still there: " + Shell.Toast);
            panel.FixAllCommand.Execute(null);
            await Settle(300);
            Check(panel.HasWord && Shown("A1") == "almma", "nor everywhere at once");
            panel.SkipCommand.Execute(null);
            await Settle(300);
            Check(panel.IsOver, "it can be left as it is");
            Book.ClosePanel();
        }
        finally
        {
            host.Spelling = windows;
        }
    }

    private async Task PaperWithoutEnd()
    {
        await NewBook();
        Fill("A1", ["1"]);
        var settings = PageSettings.Of(Sheet) with { PrintArea = new Area(0, 0, A1.MaxRows - 2, A1.MaxCols - 1) };
        Book.Do(() => Book.Editor.SetPage(Sheet, settings));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var pages = WholeBook(Book);
        Check(pages.PageCount is > 1000 and <= 100_000 && clock.Elapsed.TotalSeconds < 15, $"a print area as large as the sheet: {pages.PageCount} pages, {clock.ElapsedMilliseconds} ms");
        // A note as long as a book.
        await NewBook();
        Fill("A1", ["1"]);
        Book.Do(() => Book.Editor.SetNote(Sheet, new CellPos(0, 0), string.Concat(Enumerable.Repeat("Ez egy hosszú jegyzet, amely sokáig tart. ", 750))));
        Book.Do(() => Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { Notes = NotesOnPaper.AtEnd }));
        clock.Restart();
        pages = WholeBook(Book);
        var path = Path.Combine(OutDir, "jegyzet.pdf");
        WritePdf(pages, path, "Jegyzet");
        Check(pages.PageCount is > 5 and < 60 && clock.Elapsed.TotalSeconds < 20, $"a very long note: {pages.PageCount} pages, {clock.ElapsedMilliseconds} ms");
        // What a telephone hangs on a photograph does not go along, and neither does an address that leads somewhere else than it says.
        await NewBook();
        Fill("A1", ["1"]);
        var photo = new MemoryStream();
        var jpeg = new JpegBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(64, 64, 96, 96, PixelFormats.Gray8, null, new byte[64 * 64], 64)) } };
        jpeg.Save(photo);
        photo.Write("MOTIONVIDEO-GPS-47.4979"u8);
        var file = Path.Combine(OutDir, "mozgo.jpg");
        await File.WriteAllBytesAsync(file, photo.ToArray());
        Go("C3");
        _picker.Answers.Enqueue(file);
        Book.AddPictureCommand.Execute(null);
        await Settle(250);
        Book.ClosePanel();
        Book.Do(() => Book.Editor.SetLink(Sheet, new CellPos(0, 0), Matrix.Sheets.Editing.LinkTarget.From("https://example.org/")!));
        var pdf = Path.Combine(OutDir, "foto.pdf");
        WritePdf(WholeBook(Book), pdf, "Fotó");
        var text = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(pdf));
        Check(text.Contains("DCTDecode", StringComparison.Ordinal) && !text.Contains("MOTIONVIDEO", StringComparison.Ordinal), "the photograph is in the PDF as it is, without what was hung on it");
        Check((await new DrawnPdf(pdf).SizesAsync()).Count == 1, "and the PDF can be read");
        Check(text.Contains("https://example.org/", StringComparison.Ordinal), "an ordinary link works in it");
    }
}
