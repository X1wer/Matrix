// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Matrix.Common.Localization;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Printing;
using Matrix.Shell.Pdf;

namespace Matrix.App;

/// <summary>Printing the whole workbook, headers and footers, page breaks, notes on paper, and PDF files.</summary>
internal sealed partial class UiTest
{
    /// <summary>The pages of every sheet that can be seen, as "the whole workbook" gives them.</summary>
    private static BookPages WholeBook(WorkbookViewModel book) =>
        new([.. book.Book.Sheets.Where(s => s.State == SheetState.Visible).Select(s => new SheetPages(s, PageSettings.Of(s), book.PicturesOf(s), book.Shell.FilePath ?? book.SuggestedName, DateTime.Now))]);

    private static void WritePdf(BookPages pages, string path, string title)
    {
        using var file = File.Create(path);
        var pdf = new PdfDocument(file, title, "hu-HU");
        for (var i = 0; i < pages.PageCount; i++)
        {
            PrintViewModel.WritePage(pdf, pages, i);
        }
        pdf.Finish();
    }

    /// <summary>
    /// Lets Windows draw a page of a PDF, and lays it over the page as it is printed: how many of the small squares of the page (8 x 8 dots
    /// at 192 to an inch) have clearly another colour, in thousandths, and the largest difference (255 is black for white).
    /// </summary>
    private static async Task<(double Squares, double Most)> Apart(BookPages pages, DrawnPdf pdf, int number, string? picture)
    {
        var drawn = pages.GetPage(number);
        int w = (int)Math.Round(drawn.Size.Width * 2), h = (int)Math.Round(drawn.Size.Height * 2);
        var ours = new RenderTargetBitmap(w, h, 192, 192, PixelFormats.Pbgra32);
        ours.Render(drawn.Visual);
        var theirs = new FormatConvertedBitmap(BitmapFrame.Create(new MemoryStream(await pdf.DrawAsync(number, w, h)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Pbgra32, null, 0);
        byte[] a = new byte[w * h * 4], b = new byte[w * h * 4];
        ours.CopyPixels(a, w * 4, 0);
        theirs.CopyPixels(new Int32Rect(0, 0, Math.Min(w, theirs.PixelWidth), Math.Min(h, theirs.PixelHeight)), b, w * 4, 0);
        const int Side = 8;
        int far = 0, all = 0;
        double most = 0;
        for (var y = 0; y + Side <= h; y += Side)
        {
            for (var x = 0; x + Side <= w; x += Side)
            {
                Span<int> d = [0, 0, 0];
                for (var j = 0; j < Side; j++)
                {
                    for (int i = 0, at = (((y + j) * w) + x) * 4; i < Side; i++, at += 4)
                    {
                        d[0] += a[at] - b[at];
                        d[1] += a[at + 1] - b[at + 1];
                        d[2] += a[at + 2] - b[at + 2];
                    }
                }
                var apart = Math.Max(Math.Abs(d[0]), Math.Max(Math.Abs(d[1]), Math.Abs(d[2]))) / (double)(Side * Side);
                most = Math.Max(most, apart);
                far += apart > 48 ? 1 : 0;
                all++;
            }
        }
        if (picture is not null)
        {
            SavePng(ours, picture + "-drawn.png");
            SavePng(theirs, picture + "-pdf.png");
        }
        return (1000.0 * far / Math.Max(1, all), most);
    }

    /// <summary>
    /// A PDF as Windows draws it; only this test does that. The part of Windows that draws it breaks down when the process ends some time
    /// afterwards (0xC0000409; without it everything ends well), so such a test ends without asking it.
    /// </summary>
    private sealed class DrawnPdf(string path)
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool TerminateProcess(IntPtr process, uint code);

        private static bool _isUsed;

        /// <summary>Ends the process at once when a PDF has been drawn.</summary>
        public static void EndIfUsed(int code)
        {
            if (_isUsed)
            {
                TerminateProcess(GetCurrentProcess(), (uint)code);
            }
        }

        private readonly byte[] _file = File.ReadAllBytes(path);

        private Task<T> With<T>(Func<Windows.Data.Pdf.PdfDocument, Task<T>> work) => Task.Run(async () =>
        {
            _isUsed = true;
            using var file = new MemoryStream(_file);
            using var stream = file.AsRandomAccessStream();
            return await work(await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(stream));
        });

        /// <summary>The sizes of its pages.</summary>
        public Task<List<Size>> SizesAsync() => With(pdf => Task.FromResult(Enumerable.Range(0, (int)pdf.PageCount).Select(i =>
        {
            using var page = pdf.GetPage((uint)i);
            return new Size(page.Size.Width, page.Size.Height);
        }).ToList()));

        public Task<byte[]> DrawAsync(int number, int width, int height) => With(async pdf =>
        {
            using var page = pdf.GetPage((uint)number);
            using var into = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(into, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)width, DestinationHeight = (uint)height });
            using var copy = new MemoryStream();
            await into.AsStreamForRead().CopyToAsync(copy);
            return copy.ToArray();
        });
    }

    private PrintPage Paper => (PrintPage)Shell.Page;

    private async Task<PrintViewModel> ShowPaper()
    {
        Shell.PrintCommand.Execute(null);
        await Settle(250);
        return Paper.ViewModel;
    }

    private static string WordsOf(string pdf)
    {
        // What every letter stands for is written in packed pieces; that is enough to see which words can be searched.
        var bytes = File.ReadAllBytes(pdf);
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        var all = new System.Text.StringBuilder();
        for (var at = text.IndexOf("/FlateDecode", StringComparison.Ordinal); at >= 0; at = text.IndexOf("/FlateDecode", at + 1, StringComparison.Ordinal))
        {
            var from = text.IndexOf("stream\n", at, StringComparison.Ordinal) + 7;
            using var z = new System.IO.Compression.ZLibStream(new MemoryStream(bytes, from, bytes.Length - from), System.IO.Compression.CompressionMode.Decompress);
            using var into = new MemoryStream();
            z.CopyTo(into);
            all.Append(System.Text.Encoding.Latin1.GetString(into.ToArray())).Append('\n');
        }
        return all.ToString();
    }

    private async Task PaperWork()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        (string, Func<Task>)[] all =
        [
            ("the whole workbook on paper", PaperOfBook), ("words above and below the pages", PaperEnds), ("page breaks", PaperBreaks), ("notes on paper", PaperNotes), ("a PDF", PaperPdf), ("everything there is in a PDF", PaperLooks),
            ("the page for it in large letters", PaperLarge),
        ];
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await Part(all[i].Item1, all[i].Item2);
            }
        }
    }

    /// <summary>Three sheets, one lying, one hidden and one empty.</summary>
    private async Task ThreeSheets()
    {
        await NewBook();
        void Rows(string word, int count) => Book.Book.History.Run("undo.type", () => Fill("A1", [.. Enumerable.Range(0, count).Select(r => (object[])[r == 0 ? word : $"{word} {r}", r == 0 ? "Összeg" : $"{r * 125}"])]), null);
        Rows("Bevétel", 80);
        Book.Editor.RenameSheet(Sheet, "Bevételek");
        Book.AddSheetCommand.Execute(null);
        Rows("Kiadás", 30);
        Book.Editor.RenameSheet(Sheet, "Kiadások");
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { Landscape = true });
        Book.AddSheetCommand.Execute(null);
        Rows("Titok", 5);
        var secret = Sheet;
        Book.AddSheetCommand.Execute(null);
        Book.Editor.SetSheetHidden(secret, true);
        Book.Show(Book.Book.Sheets[0]);
        await Settle();
    }

    private async Task PaperOfBook()
    {
        await ThreeSheets();
        var vm = await ShowPaper();
        Same(2, vm.Pages.PageCount, "one sheet at first");
        Check(vm.HasSheets && vm.BookText.Contains('3'), "the whole workbook is offered: " + vm.BookText);
        var before = Book.Book.History.Position;
        vm.What = PrintWhat.Book;
        await Settle();
        Same(3, vm.Pages.PageCount, "the pages of all sheets; an empty one takes no paper, a hidden one stays hidden");
        Same("Bevételek, Kiadások", string.Join(", ", vm.Pages.Parts.Select(p => p.Sheet.Name)), "in their order");
        vm.Shown = 2;
        Check(vm.Landscape && vm.PageText.Contains("Kiadások"), "the settings are those of the sheet that is seen: " + vm.PageText);
        await Shot("paper-book");
        Usable("the page for printing");
        vm.PageNumbers = true;
        Same("3 | 1", $"{Book.Book.Sheets.Count(s => PageSettings.Of(s).Footer == "&C&P / &N")} | {Book.Book.History.Position - before}", "a change holds for all sheets that are printed, and is one step to undo");
        Check(PageSettings.Of(Book.Book.Sheets[1]).Landscape && !PageSettings.Of(Book.Book.Sheets[0]).Landscape, "and nothing else about them changes");
        vm.ForAll = false;
        vm.Shown = 0;
        vm.GridLines = true;
        Check(PageSettings.Of(Book.Book.Sheets[0]).GridLines && !PageSettings.Of(Book.Book.Sheets[1]).GridLines, "without the tick only the sheet that is seen changes");
        vm.Sheets[0].IsChosen = false;
        Same("Kiadások", string.Join(", ", vm.Pages.Parts.Select(p => p.Sheet.Name)), "a sheet can be left out");
        foreach (var s in vm.Sheets)
        {
            s.IsChosen = false;
        }
        Check(vm.IsEmpty && !vm.PrintCommand.CanExecute(null) && !vm.PdfCommand.CanExecute(null), "with none of them there is nothing to print");
        await Shot("paper-nothing");
        foreach (var s in vm.Sheets)
        {
            s.IsChosen = true;
        }

        // Fitted to a number of pages.
        vm.What = PrintWhat.Sheet;
        vm.Fit = PrintFit.Pages;
        Same("1 x 2", $"{vm.WideText} x {vm.TallText}", "at first on two pages under each other");
        vm.TallText = "4";
        vm.WideText = "";
        Check(PageSettings.Of(Sheet) is { FitWidth: false, FitHeight: true, Tall: 4 }, "the numbers are kept");
        vm.TallText = "sok";
        Same("4", vm.TallText, "what is no number changes nothing");
        vm.Fit = PrintFit.Normal;

        // Through the way that leads to a printer, into a file: every page has its own paper.
        vm.What = PrintWhat.Book;
        vm.PrintCommand.Execute(null);
        await Settle();
        var printing = (TestPrinting)host.Printing;
        using (var document = new System.Windows.Xps.Packaging.XpsDocument(printing.File, FileAccess.Read))
        {
            var pages = document.GetFixedDocumentSequence()!.References.SelectMany(r => r.GetDocument(false)!.Pages).ToList();
            Same(3, pages.Count, "all pages go to the printer");
            var tickets = document.FixedDocumentSequenceReader.FixedDocuments.SelectMany(d => d.FixedPages).Select(p => p.PrintTicket?.PageOrientation.ToString() ?? "-").ToList();
            Same("Portrait, Portrait, Landscape", string.Join(", ", tickets), "each with its own paper");
        }
        Check(printing.Title is { Length: > 0 } title && !title.Contains(Loc.Get("Menu_Print")), "the printer's list shows the name of the document: " + printing.Title);
        Shell.BackCommand.Execute(null);
        await Settle();
    }

    private async Task PaperEnds()
    {
        await ThreeSheets();
        var vm = await ShowPaper();
        vm.SheetTitle = true;
        vm.PageNumbers = true;
        Same("&C&\"-,Bold\"&A|&C&P / &N", PageSettings.Of(Sheet).Header + "|" + PageSettings.Of(Sheet).Footer, "the two usual ones");
        vm.IsEndsOpen = true;
        await Settle(200);
        var fields = All<TextBox>(Paper).Where(t => t.DataContext is EndField).ToList();
        Same("[Munkalap] | [Oldalszám] / [Oldalak]", $"{fields[1].Text} | {fields[4].Text}", "are seen as words");
        fields[0].Focus();
        fields[0].RaiseEvent(new RoutedEventArgs(UIElement.GotFocusEvent, fields[0]));
        fields[0].Text = "Készült: ";
        fields[0].CaretIndex = fields[0].Text.Length;
        PressButton(All<Button>(Paper).Single(b => b.DataContext is Matrix.Sheets.UI.Panels.Option<string> { Value: "[Dátum]" }));
        await Settle();
        Same("Készült: [Dátum]", fields[0].Text, "a button puts a word where the writing is");
        Check(PageSettings.Of(Sheet).Header.StartsWith("&LKészült: &D&C", StringComparison.Ordinal), "and it is kept: " + PageSettings.Of(Sheet).Header);
        Check(All<TextBox>(Paper).Contains(fields[0]), "the field stays the same while one writes in it");
        fields[5].Text = "12 & 5 [Oldalszám+3]";
        await Task.Delay(900);
        await Settle();
        Same("&C&P / &N&R12 && 5 &P+3", PageSettings.Of(Sheet).Footer, "what is typed is taken at a pause");
        vm.EndsSize = vm.EndsSizes.First(z => z.Value == 14);
        vm.EndsBold = true;
        Check(PageSettings.Of(Sheet).Footer == "&C&14&\"-,Bold\"&P / &N&R&14&\"-,Bold\"12 && 5 &P+3", "larger and bold: " + PageSettings.Of(Sheet).Footer);
        await Shot("paper-ends");
        ((ScrollViewer)Paper.FindName("Options")).ScrollToEnd();
        await Shot("paper-ends-more");
        Usable("the fields for words above and below");
        vm.FirstBare = true;
        Check(PageSettings.Of(Sheet) is { OtherFirst: true, FirstHeader: "" } && vm.FirstBare && !vm.HasOtherEnds, "none on the first page");
        SavePages(vm.Pages, "paper-ends");
        fields[2].Text = new string('x', 290);
        await Task.Delay(900);
        await Settle();
        Check(vm.HasEndsWrong && PageSettings.Of(Sheet).Header.Length < 255, "one that is too long is not taken, and the reason is told");
        fields[2].Text = "";
        await Task.Delay(900);
        Check(!vm.HasEndsWrong, "until it is put right");
        vm.PageNumbers = false;
        Same("", PageSettings.Of(Sheet).Footer, "without page numbers both places with one are empty");
        Shell.BackCommand.Execute(null);
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { OtherEven = true, EvenHeader = "&Cpáros" });
        vm = await ShowPaper();
        Check(vm.HasOtherEnds, "other words on every second page are told about");
        vm.SameEndsCommand.Execute(null);
        Check(!vm.HasOtherEnds && !PageSettings.Of(Sheet).OtherEven, "and can be ended");
        Shell.BackCommand.Execute(null);
        await Settle();
    }

    private async Task PaperBreaks()
    {
        await ThreeSheets();
        Go("A1:XFD1");
        Book.BreakCommand.Execute("row");
        Check(Shell.Toast is { } reason && reason.Contains("első sor") && PageBreaks.Of(Sheet).IsEmpty, "no break above the first row: " + Shell.Toast);
        Go("B21");
        Book.BreakCommand.Execute("row");
        Book.BreakCommand.Execute("col");
        Same("20|1", $"{string.Join(",", PageBreaks.Of(Sheet).Rows)}|{string.Join(",", PageBreaks.Of(Sheet).Cols)}", "a new page begins with the selected row, and with the selected column");
        await Shot("paper-breaks");
        var with = Dots(Appearance.ColorOf("MxAccentBrush"));
        Book.ShowPagesCommand.Execute(null);
        await Settle(200);
        Check(Book.ShowsPages && Book.EdgesOf(Sheet).Around is { Count: 6 } && Dots(Appearance.ColorOf("MxAccentBrush")) > with + 300, "the edges of all pages can be seen");
        await Shot("paper-edges");
        Book.ShowPagesCommand.Execute(null);
        var vm = await ShowPaper();
        Same(6, vm.Pages.PageCount, "the pages begin there");
        Check(vm.HasBreaks && vm.BreaksText.Contains('2'), "the page for printing tells about them: " + vm.BreaksText);
        vm.Fit = PrintFit.Width;
        Same(3, vm.Pages.PageCount, "fitted to the width only those between rows count");
        vm.Fit = PrintFit.Page;
        Same(1, vm.Pages.PageCount, "on one page none does");
        Check(vm.BreaksText.Contains("nem számítanak"), "and that is said: " + vm.BreaksText);
        vm.Fit = PrintFit.Normal;
        vm.ClearBreaksCommand.Execute(null);
        Same(2, vm.Pages.PageCount, "they can be taken away");
        Shell.BackCommand.Execute(null);
        await Settle();
        Shell.UndoCommand.Execute(null);
        Same(2, PageBreaks.Of(Sheet).Count, "undone in one step");
        Go("A5");
        Book.InsertRowsCommand.Execute(null);
        Same("21", string.Join(",", PageBreaks.Of(Sheet).Rows), "a break goes along with its row");
        Go("A22:A22");
        Book.BreakCommand.Execute("none");
        Same(1, PageBreaks.Of(Sheet).Count, "one can be taken away by itself");
        Go("H40");
        Book.BreakCommand.Execute("none");
        Check(Shell.Toast == Loc.Get("Break_NoneHere"), "where there is none, that is said");

        // Several areas to print, each on its own page.
        Book.Place.Select(Range("A1:B5"));
        Book.Place.Select(Range("A30:B32"), add: true);
        Book.PrintAreaCommand.Execute(true);
        Same("A1:B5,A30:B32", PageSettings.Of(Sheet).PrintAreas, "several areas are printed");
        vm = await ShowPaper();
        Check(vm.Pages.PageCount >= 2 && vm.WholeText.Contains("A30:B32"), "each begins a page: " + vm.WholeText);
        Shell.BackCommand.Execute(null);
        await Settle();

        // While it is recorded.
        Go("A10");
        Book.RecordCommand.Execute(null);
        await Settle();
        Book.BreakCommand.Execute("row");
        Book.BreakCommand.Execute("clear");
        Book.StopRecordingCommand.Execute(null);
        await Settle();
        Same("Új oldal a kijelölt sortól, Minden oldaltörés levétele", string.Join(", ", Book.Book.Recordings[^1].Recording!.Steps.Select(Matrix.Sheets.UI.Panels.StepText.What)), "a recording knows them");
        Book.ClosePanel();
    }

    private static Area Range(string text) => A1.TryRange(text, out var a) ? a : throw new ArgumentException(text);

    private async Task PaperNotes()
    {
        await ThreeSheets();
        var vm = await ShowPaper();
        Check(!vm.HasNotes, "without notes nothing is asked about them");
        Shell.BackCommand.Execute(null);
        Book.Editor.SetNote(Sheet, new CellPos(2, 1), "Ezt még meg kell nézni.");
        Book.Editor.SetNote(Sheet, new CellPos(8, 0), string.Join(' ', Enumerable.Repeat("Hosszú jegyzet, amely több oldalon át tart, és egyetlen szó sem veszhet el belőle.", 150)) + "\nVége.");
        vm = await ShowPaper();
        Check(vm.HasNotes && vm.NoteChoices.Count == 2, "with notes it is asked where they go");
        var before = vm.Pages.PageCount;
        vm.Notes = vm.NoteChoices.Single(n => n.Value == NotesOnPaper.AtEnd);
        Check(vm.Pages.PageCount >= before + 2, $"they come on pages of their own: {before} and {vm.Pages.PageCount - before}");
        Same(NotesOnPaper.AtEnd, PageSettings.Of(Sheet).Notes, "that is kept in the file");
        vm.Shown = before;
        await Shot("paper-notes");
        vm.Shown = vm.Pages.PageCount - 1;
        await Shot("paper-notes-last");
        Shell.BackCommand.Execute(null);
        await Settle();
    }

    private async Task PaperPdf()
    {
        await ThreeSheets();
        Book.Editor.SetLink(Sheet, new CellPos(3, 0), LinkTarget.FromTyped("https://example.com/a?b=1&c=(2)")!);
        var vm = await ShowPaper();
        vm.What = PrintWhat.Book;
        vm.PageNumbers = true;
        var path = Path.Combine(host.Paths.DataDir, "könyvelés 2026.pdf");
        File.Delete(path);
        _picker.Answers.Enqueue(null);
        await vm.SavePdfAsync();
        Check(!File.Exists(path) && !Shell.HasDialog, "without a name no PDF is made");
        _picker.Answers.Enqueue(path[..^4]);
        var saving = vm.SavePdfAsync();
        await Until(() => Shell.HasDialog, "the PDF is ready");
        Check(_picker.Offered!.EndsWith(".pdf", StringComparison.Ordinal), "a name is offered: " + _picker.Offered);
        Check(Shell.Dialog!.Text.Contains("könyvelés 2026.pdf") && Shell.Dialog.Text.Contains('3'), "it is told what has been made: " + Shell.Dialog.Text);
        await Shot("paper-pdf");
        await Answer(0);
        await saving;
        Same(path, ((TestOpener)host.Opener).Opened[^1], "it can be opened at once");
        var pdf = new DrawnPdf(path);
        var sizes = await pdf.SizesAsync();
        Same(3, sizes.Count, "all pages are in it");
        Check(sizes[2].Width > sizes[2].Height, "one of them lies");
        for (var i = 0; i < 3; i++)
        {
            var (squares, most) = await Apart(vm.Pages, pdf, i, Path.Combine(OutDir, $"pdf-{i + 1}"));
            Check(squares < 0.5 && most < 90, $"page {i + 1} looks as it is printed ({squares:0.0}, {most:0})");
        }
        var raw = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        Check(raw.Contains(@"/URI (https://example.com/a?b=1&c=\(2\))"), "the link leads where it did");
        Check(!raw.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase) && !raw.Contains("/Author"), "nothing about the user is in it");
        var words = WordsOf(path);
        Check(words.Contains("<00E9>") && words.Contains("beginbfchar"), "its texts can be searched");
        Check(Directory.GetFiles(Path.GetDirectoryName(path)!, "*" + Matrix.Common.Files.SafeFile.TempMark).Length == 0, "nothing is left behind");

        // What the next cell cuts off is not in the file either.
        Fill("A1", ["Látható eleje és a levágott Ж vége", "x"]);
        Go("A1");
        var cut = Path.Combine(OutDir, "cut.pdf");
        WritePdf(WholeBook(Book), cut, "Vágás");
        Check(!WordsOf(cut).Contains("<0416>") && WordsOf(cut).Contains("<004C>"), "what is cut off on paper is not in the PDF");

        // Another program has it open.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            _picker.Answers.Enqueue(path);
            saving = vm.SavePdfAsync();
            await Until(() => Shell.HasDialog, "it is told that it did not work");
            Check(Shell.Dialog!.Text == Loc.F("Pdf_InUse", "könyvelés 2026.pdf"), "with the reason: " + Shell.Dialog.Text);
            await Answer(-1);
            await saving;
        }

        // A long one can be stopped; the one that was there stays.
        Shell.BackCommand.Execute(null);
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { PrintArea = Range("A1:B30000") });
        vm = await ShowPaper();
        Check(vm.Pages.PageCount > 500, $"many pages: {vm.Pages.PageCount}");
        var old = File.ReadAllBytes(path);
        _picker.Answers.Enqueue(path);
        saving = vm.SavePdfAsync();
        await Until(() => Shell.CanStop, "it can be stopped");
        Check(Shell.Busy!.Contains("Készül a PDF"), "it is shown how far it is: " + Shell.Busy);
        Shell.StopCommand!.Execute(null);
        await saving;
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(old) && Directory.GetFiles(Path.GetDirectoryName(path)!, "*" + Matrix.Common.Files.SafeFile.TempMark).Length == 0, "stopped: the old file is as it was");
        Shell.BackCommand.Execute(null);

        // A workbook with a password: its PDF has none, and that is asked about.
        var closed = Path.Combine(host.Paths.DataDir, "zárt.xlsx");
        _picker.Answers.Enqueue(closed);
        await Shell.SetPasswordAsync("alma-körte-7");
        Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { PrintArea = null });
        vm = await ShowPaper();
        saving = vm.SavePdfAsync();
        await Until(() => Shell.HasDialog, "a question");
        Same(Loc.Get("Pdf_OpenTitle"), Shell.Dialog!.Title, "the password does not protect the PDF, and that is said");
        await Answer(-1);
        await saving;
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(old), "without an answer nothing is made");
        Shell.BackCommand.Execute(null);
        await Settle();
    }

    /// <summary>One sheet with everything that can be drawn, on paper and in a PDF.</summary>
    private async Task PaperLooks()
    {
        await NewBook();
        Fill("A1", ["Árvíztűrő tükörfúrógép", "1234,5", "", "ffi fl AV To"], ["שלום עולם", "مرحبا", "日本語", "Ελληνικά Ж"], ["x² ½ € 😀", "=1/3", "=1/0", "'007"], ["hosszú szöveg, amely több sorba törik a cellában", "50", "80", "20"]);
        var fonts = new[] { "Calibri", "Arial", "Times New Roman", "Cambria", "Courier New", "Segoe UI", "Impact", "Symbol", "Georgia", "Source Han Sans JP" };
        for (var i = 0; i < fonts.Length; i++)
        {
            Fill($"A{6 + i}", [$"{fonts[i]}: Őrült írás 日本"]);
            Go($"A{6 + i}");
            Book.Editor.SetStyle(Sheet, Book.Place.Areas, new StyleChange { FontName = fonts[i], Bold = i % 2 == 1, Italic = i % 3 == 1, Color = 0x204060 * (i % 3), FontSize = 9 + i });
        }
        Go("D3");
        Book.Editor.SetStyle(Sheet, Book.Place.Areas, new StyleChange { Rotation = 35, Fill = 0xFFE0A0, Underline = Underline.Double, Strike = true });
        Go("A4");
        Book.Editor.SetStyle(Sheet, Book.Place.Areas, new StyleChange { Wrap = true });
        foreach (var (style, i) in Enum.GetValues<LineStyle>().Where(l => l != LineStyle.None).Select((l, i) => (l, i)))
        {
            Go($"F{2 + i}");
            Book.Editor.SetBorders(Sheet, Book.Place.Areas, BorderKind.All, style, new Rgb(0x3060C0));
        }
        var at = Book.PicturesOf(Sheet).Count;
        Book.Editor.AddPicture(Sheet, MakePicture(40, 30, Color.FromArgb(120, 200, 30, 60)), View.Grid.Room.PlaceOf(new Rect(20, 420, 160, 120)));
        Check(Book.PicturesOf(Sheet).Count == at + 1, "a picture one can see through");
        Go("A1");
        await Settle();
        var pages = WholeBook(Book);
        var path = Path.Combine(OutDir, "looks.pdf");
        WritePdf(pages, path, "Minden");
        var pdf = new DrawnPdf(path);
        for (var i = 0; i < pages.PageCount; i++)
        {
            var (squares, most) = await Apart(pages, pdf, i, Path.Combine(OutDir, $"looks-{i + 1}"));
            Check(squares < 0.5 && most < 90, $"page {i + 1} with everything looks as it is printed ({squares:0.0}, {most:0})");
        }
    }

    private async Task PaperLarge()
    {
        await ThreeSheets();
        host.Settings.Update(s => s.TextScale = 2.5);
        await Settle(300);
        var vm = await ShowPaper();
        vm.What = PrintWhat.Book;
        vm.IsEndsOpen = true;
        await Shot("paper-250");
        Usable("the page for printing in large letters");
        host.Settings.Update(s => s.TextScale = 1);
        await Settle(200);
        foreach (var theme in new[] { ThemeChoice.Dark, ThemeChoice.Neon })
        {
            Appearance.ApplyTheme(theme);
            await Shot("paper-" + theme);
        }
        Appearance.ApplyTheme(ThemeChoice.Light);
        Loc.Instance.SetLanguage("en");
        await Shot("paper-en");
        Loc.Instance.SetLanguage("hu");
        Shell.BackCommand.Execute(null);
        await Settle();
        Shell.MenuCommand.Execute(null);
        await Settle(200);
        await Shot("paper-menu");
        PressButton(All<Button>(_window).Single(b => b.CommandParameter is "pdf"));
        await Settle(400);
        Check(((Button)Paper.FindName("PdfButton")).IsFocused, "from the menu one gets to the button that makes a PDF");
        Shell.BackCommand.Execute(null);
        await Settle();
        View.Ribbon.Show(4);
        await Shot("paper-ribbon");
    }

    /// <summary>
    /// Not a test of its own: makes a PDF of every workbook of a folder (MATRIX_PRINT), to be laid beside those Excel makes of them, and with
    /// MATRIX_PRINT_LOOK=1 tells how much Windows' picture of them differs from the printed page.
    /// </summary>
    private async Task PrintFolder()
    {
        if (Environment.GetEnvironmentVariable("MATRIX_PRINT") is not { Length: > 0 } folder)
        {
            return;
        }
        var looks = Environment.GetEnvironmentVariable("MATRIX_PRINT_LOOK") == "1";
        var turn = (Environment.GetEnvironmentVariable("MATRIX_PRINT_PART") ?? "0/1").Split('/').Select(int.Parse).ToArray();
        foreach (var file in Directory.GetFiles(folder, "*.xls?").Order(StringComparer.Ordinal).Where((_, i) => i % turn[1] == turn[0]))
        {
            var opening = Shell.OpenAsync(file);
            for (var i = 0; i < 400 && !opening.IsCompleted; i++)
            {
                await Task.Delay(25);
                Shell.Dialog?.CloseCommand.Execute(null);
            }
            var window = host.FindWindow(file);
            if (window?.ViewModel.Document is not WorkbookViewModel book)
            {
                Note("not opened: " + file);
                continue;
            }
            var pdf = Path.ChangeExtension(file, ".matrix.pdf");
            try
            {
                var pages = WholeBook(book);
                if (pages.PageCount is <= 0 or >= 400)
                {
                    Note($"{pages.PageCount} pages: {Path.GetFileName(file)}");
                }
                else
                {
                    WritePdf(pages, pdf, Path.GetFileName(file));
                    if (looks)
                    {
                        var read = new DrawnPdf(pdf);
                        Check((await read.SizesAsync()).Count == pages.PageCount, $"{Path.GetFileName(file)}: {pages.PageCount} pages");
                        for (var i = 0; i < Math.Min(4, pages.PageCount); i++)
                        {
                            var (squares, most) = await Apart(pages, read, i, null);
                            if (squares > 0.5 || most > 90)
                            {
                                await Apart(pages, read, i, Path.Combine(OutDir, $"{Path.GetFileNameWithoutExtension(file)}-{i + 1}"));
                            }
                            Note($"apart {squares:0.0} {most:0} {Path.GetFileName(file)} page {i + 1}");
                        }
                    }
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Check(false, $"{Path.GetFileName(file)}: {e}");
            }
            if (window != _window)
            {
                window.Close();
                window.ViewModel.Dialog?.Choices[^1].Command.Execute(null);
            }
        }
    }
}
