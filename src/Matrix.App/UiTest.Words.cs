// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Spelling while one types: the lines under wrong words, their menu, what is put right by itself, notes, and a computer without a dictionary. The dictionary is a small one of the test.</summary>
internal sealed partial class UiTest
{
    private async Task WordsWhileTyping()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { WordsLined, WordsMenu, WordsCorrected, WordsInBoxes, WordsUnknown, WordsOptions, WordsNobodyWaits, WordsLooks, WordsReviewed };
        var windows = host.Spelling;
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
                host.Spelling = windows;
                Book.SheetsModule.ChangeSettings(s => (s.KnownWords, s.LeftWords, s.WordPairs, s.SpellLanguage, s.MarksWords, s.CorrectsWords) = ([], [], [], "", true, true));
            }
        }
    }

    private const string FewWords = "alma almát körte szilva a az és két három piros szép nagyon kosárban van hogy vettem tegnap bolt boltban számla nem jó erre kell figyelni ez itt volt költség összesen még egyszer hosszú szöveg amely több sorba törik hónap bevétel közepén fér ki végén kis";

    private Matrix.Shell.TestSpelling FewWordsKnown()
    {
        var words = new Matrix.Shell.TestSpelling();
        words.Words["hu-HU"] = [.. FewWords.Split(' ')];
        host.Spelling = words;
        return words;
    }

    /// <summary>Everything that can be seen has been looked at, and is drawn.</summary>
    private async Task Looked()
    {
        for (var i = 0; i < 200; i++)
        {
            await Settle(15);
            if (host.Words.IsIdle && View.Grid.IsDrawn)
            {
                await Settle(20);
                if (host.Words.IsIdle && View.Grid.IsDrawn)
                {
                    return;
                }
            }
        }
        Check(false, "the words are looked at in the end");
    }

    private string Lined => string.Join(" ", View.Grid.Lined.Select(s => $"{s.At}:{s.Word}"));

    private static ContextMenu? OpenMenu => PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual).OfType<FrameworkElement>().SelectMany(All<ContextMenu>).FirstOrDefault(m => m.IsOpen);

    private static void CloseMenu()
    {
        if (OpenMenu is { } menu)
        {
            menu.IsOpen = false;
        }
    }

    private static string TextOf(MenuItem item) => item.Header is TextBlock t ? t.Text : item.Header?.ToString() ?? "";

    private static MenuItem? ItemOf(ContextMenu menu, string text) => menu.Items.OfType<MenuItem>().FirstOrDefault(i => TextOf(i) == text);

    // ---- 1 ----

    private async Task WordsLined()
    {
        FewWordsKnown();
        await NewBook();
        Go("A1");
        Type("almma");
        await Looked();
        Same("A1:almma", Lined, "a wrong word has a line as soon as it is typed");
        var red = Matrix.Shell.Appearance.ColorOf("MxCriticalBrush");
        Check(Dots(red) > 8, $"it can be seen ({Dots(red)} points)");
        await Shot("lined");
        Type("alma és körte");
        Type("12");
        Type("=\"almmafa\"");
        Type("AB-12-körrte");
        Type("Kovács János");
        Type("valaki@peldda.hu");
        Type("KÖRRTE");
        Type("Szép körrte, szilvva és almma");
        await Looked();
        Same("A1:almma A9:körrte A9:szilvva A9:almma", Lined, "numbers, formulas, codes, names, addresses and capitals have none, and each wrong word has its own");
        var places = View.Grid.Lined.Select(View.Grid.PlaceOf).ToList();
        Check(places[1].Right < places[2].Left && places[2].Right < places[3].Left && places.All(p => p is { Width: > 15, Height: > 8 }), "each under its own word: " + string.Join(" ", places.Select(p => $"{p.Left:0}-{p.Right:0}")));
        // Merged, wrapped, turned, raised, centred, on the right, and running over its neighbour.
        Fill("C1", ["körrte a közepén"], [""], ["hosszú szöveg amely több sorba törik és almma"], ["almma2"], ["H2O almma"], ["szilvva"], ["nagyon hosszú szöveg amely nem fér ki és a végén körrte"]);
        Book.Editor.SetStyle(Sheet, [Area.Of(2, 2)], new StyleChange { Wrap = true });
        Book.Editor.Merge(Sheet, Matrix.Sheets.Model.A1.TryRange("C1:E1", out var merged) ? merged : default, false);
        Book.Editor.SetStyle(Sheet, [Area.Of(0, 2)], new StyleChange { HAlign = HAlign.Center });
        Book.Editor.SetLetters(Sheet, 4, 2, 1, 1, new StyleChange { Raise = Raise.Sub });
        Book.Editor.SetStyle(Sheet, [Area.Of(5, 2)], new StyleChange { Rotation = 45, HAlign = HAlign.Right });
        Book.Editor.SetHeight(Sheet, 5, 5, 60);
        await Looked();
        Same("C1:körrte C3:almma C5:almma C6:szilvva C7:körrte", string.Join(" ", View.Grid.Lined.Where(s => s.At.Col == 2).OrderBy(s => s.At.Row).Select(s => $"{s.At}:{s.Word}")), "in cells of every kind");
        var row = View.Grid.RectOf(2, 2)!.Value;
        var broken = View.Grid.PlaceOf(View.Grid.Lined.First(s => s.At == new CellPos(2, 2)));
        Check(broken.Top > row.Top + (row.Height / 2) && row.Contains(broken), $"where the text is broken into lines, under the line it is in ({broken}, {row})");
        var far = View.Grid.PlaceOf(View.Grid.Lined.First(s => s.At == new CellPos(6, 2)));
        Check(far.Left > View.Grid.RectOf(6, 2)!.Value.Right, "also where the text runs over the cells beside it");
        await Shot("lined-all-kinds");
        // Something that lies on the sheet hides the line as it hides the word.
        var before = Dots(red);
        Go("A9");
        Book.AddShape("rect", "", new ShapeDress());
        Book.ChoosePicture(null);
        await Looked();
        Check(Dots(red) < before, $"a shape on it hides the line ({before} → {Dots(red)})");
        Shell.UndoCommand.Execute(null);
        // Frozen, scrolled and enlarged.
        Go("B2");
        Book.FreezeCommand.Execute("here");
        View.Grid.ScrollTo(5, 1);
        await Looked();
        Check(!Lined.Contains("C3:", StringComparison.Ordinal) && Lined.Contains("C1:körrte", StringComparison.Ordinal) && Lined.Contains("A9:szilvva", StringComparison.Ordinal), "with frozen rows, scrolled: " + Lined);
        Book.FreezeCommand.Execute("none");
        View.Grid.ScrollTo(0, 0);
        // Nothing of it gets into the file or onto paper.
        await Looked();
        var file = AllOfTheFile();
        var pdf = await PdfOf("jelekkel");
        Book.ChangeWords(s => s.MarksWords = false);
        await Looked();
        Check(Lined.Length == 0 && Dots(red) == 0, "turned off, there are none");
        Check(file == AllOfTheFile(), "the file is the same with and without them");
        Same(WordsOf(pdf), WordsOf(await PdfOf("jelek nélkül")), "and so is the paper");
        Book.ChangeWords(s => s.MarksWords = true);
        // A locked cell cannot be put right: a line would only be in the way.
        Book.Editor.Protect(Sheet, Permissions.None);
        await Looked();
        Same("", Lined, "none on cells that are locked");
        Shell.UndoCommand.Execute(null);
        await Looked();
        Check(Lined.Length > 0, "unlocked, they are there again");
        Go("A9");
        Check(Book.SpokenPlace.Contains("hibásnak tűnő szó: körrte, szilvva, almma", StringComparison.Ordinal), "a screen reader says it: " + Book.SpokenPlace);
        Go("A2");
        Check(!Book.SpokenPlace.Contains("hibás", StringComparison.Ordinal), "and nothing where all is well");
    }

    /// <summary>All parts of the file as it would be saved now, but for the time of saving.</summary>
    private string AllOfTheFile()
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(Book.RecoveryCopy(default).Content()));
        return string.Join("\n", zip.Entries.Where(e => !e.FullName.StartsWith("docProps/", StringComparison.Ordinal)).OrderBy(e => e.FullName, StringComparer.Ordinal).Select(e =>
        {
            using var reader = new StreamReader(e.Open());
            return e.FullName + ": " + reader.ReadToEnd();
        }));
    }

    private async Task<string> PdfOf(string name)
    {
        var path = Path.Combine(host.Paths.DataDir, name + ".pdf");
        File.Delete(path);
        var vm = await ShowPaper();
        _picker.Answers.Enqueue(path);
        var saving = vm.SavePdfAsync();
        await Until(() => Shell.HasDialog, "the PDF is ready");
        await Answer(1);
        await saving;
        Shell.Home();
        await Settle(200);
        return path;
    }

    // ---- 2 ----

    private async Task WordsMenu()
    {
        var words = FewWordsKnown();
        await NewBook();
        Go("B2");
        Type("szép almma és körrte");
        Fill("B5", ["Zsuzsi"], ["almma"]);
        await Looked();
        Same("B2:almma B2:körrte B5:Zsuzsi B6:almma", Lined, "words to do something about");
        var second = View.Grid.Lined[1];
        var place = View.Grid.PlaceOf(second);
        var before = Book.Book.History.Position;
        View.Grid.Press(new Point(place.Left + (place.Width / 2), place.Top + (place.Height / 2)), true, 1, ModifierKeys.None);
        await Until(() => OpenMenu is not null, "the right button opens a menu");
        await Settle(200);
        var menu = OpenMenu!;
        Same("Javítás erre: körte", TextOf((MenuItem)menu.Items[0]!), "what the word under the mouse may have been comes first");
        Check(ItemOf(menu, "Ez a szó mindig jó: körrte") is not null && ItemOf(menu, "Aláhúzás és automatikus javítás…") is not null && menu.Items.OfType<MenuItem>().Any(i => i.Command == Book.CopyCommand), "with what else can be done, and the rest of the menu");
        SavePng(Seen(menu), Path.Combine(OutDir, "words-menu.png"));
        ((MenuItem)menu.Items[0]!).Command.Execute(null);
        menu.IsOpen = false;
        await Looked();
        Same("szép almma és körte", Shown("B2"), "it is put right");
        Same((before + 1, "undo.spelling"), (Book.Book.History.Position, Book.Book.History.UndoName!), "as one step");
        Same("B2:almma B5:Zsuzsi B6:almma", Lined, "the line goes with it");
        Go("H9");
        Shell.UndoCommand.Execute(null);
        await Looked();
        Same("szép almma és körrte|B2", Shown("B2") + "|" + Book.Place.Active, "one step back, and one sees where");
        // With the keyboard the first word of the cell is meant.
        View.Grid.Press(Key.Apps, ModifierKeys.None);
        await Until(() => OpenMenu is not null, "the menu key");
        await Settle(100);
        Same("Javítás erre: alma", TextOf((MenuItem)OpenMenu!.Items[0]!), "the first word of the cell");
        CloseMenu();
        await Settle(100);
        // Beside the words the first one of the cell is meant as well, and elsewhere there is nothing of it.
        Check(TextOf((MenuItem)Ribbon.CellMenu(Book, View.Grid.WordAt(MiddleOf("B6"))).Items[0]!).StartsWith("Javítás erre: alma", StringComparison.Ordinal), "on a word in the middle of its cell");
        Check(View.Grid.WordAt(MiddleOf("D8")) is null && Ribbon.CellMenu(Book, null).Items.OfType<MenuItem>().All(i => !TextOf(i).StartsWith("Javítás", StringComparison.Ordinal)), "a cell without one has the menu it always had");
        // A name is right: this program remembers it, for all workbooks.
        var name = View.Grid.Lined.First(s => s.Word == "Zsuzsi");
        var nothing = Ribbon.CellMenu(Book, name);
        Check(nothing.Items[0] is MenuItem { IsEnabled: false } none && TextOf(none) == "Erre nincs javaslat: Zsuzsi", "nothing it could have been: that is said");
        ItemOf(nothing, "Ez a szó mindig jó: Zsuzsi")!.Command.Execute(null);
        await Looked();
        Same("B2:almma B2:körrte B6:almma", Lined, "a word that is right loses its line");
        Check(Book.SheetsModule.Settings.KnownWords is ["Zsuzsi"] && !words.Words["hu-HU"].Contains("Zsuzsi") && Shell.Toast!.Contains("a Windows szótárába nem került", StringComparison.Ordinal), "remembered here and not in the dictionary, and that is said: " + Shell.Toast);
        Fill("C5", ["zsuzsi"]);
        await Looked();
        Check(!Lined.Contains("suzsi", StringComparison.Ordinal), "whatever its first letter is");
        // Changed meanwhile, the menu that is still open does no harm.
        var old = View.Grid.Lined[0];
        var late = Ribbon.CellMenu(Book, old);
        Fill("B2", ["más"]);
        ((MenuItem)late.Items[0]!).Command.Execute(null);
        Same("más", Shown("B2"), "a menu that is too late changes nothing");
        // Sheets that are together: what would reach only one of them is not done.
        Fill("B2", ["almma"]);
        Book.AddSheetCommand.Execute(null);
        await Settle(200);
        Book.Show(Book.Book.Sheets[0]);
        Book.ToggleTogether(Book.Book.Sheets[1]);
        await Looked();
        Go("B2");
        ((MenuItem)Ribbon.CellMenu(Book, Book.FirstWrong(new CellPos(1, 1))).Items[0]!).Command.Execute(null);
        Same("almma", Shown("B2"), "not among sheets that are together: " + Shell.Toast);
        Book.ApartCommand.Execute(null);
    }

    // ---- 3 ----

    private async Task WordsCorrected()
    {
        FewWordsKnown();
        await NewBook();
        var settings = Book.SheetsModule.Settings;
        var history = Book.Book.History;
        Go("A1");
        Type("nem hgoy jó");
        await Looked();
        Same("nem hogy jó|A2", Shown("A1") + "|" + Book.Place.Active, "put right when it has been typed");
        Check(Shell.Toast is { } said && said.Contains("hgoy → hogy", StringComparison.Ordinal) && said.Contains("Ctrl+Z", StringComparison.Ordinal), "it is said, and how to go back: " + Shell.Toast);
        var accent = Matrix.Shell.Appearance.ColorOf("MxAccentBrush");
        Go("F20");
        await Looked();
        Check(Book.JustCorrected(Sheet, 0, 0) is [{ To: "hogy" }], "and the word has a line of its own");
        var with = Dots(accent);
        await Shot("corrected");
        Check(ItemOf(Ribbon.CellMenu(Book), "Vissza arra, amit beírtam: hgoy") is null, "elsewhere there is nothing to take back");
        Go("A1");
        Check(ItemOf(Ribbon.CellMenu(Book), "Vissza arra, amit beírtam: hgoy") is not null, "in the cell there is");
        Same(Editor.AutoCorrectStep, history.UndoName, "the last step is the correction alone");
        Go("F20");
        Shell.UndoCommand.Execute(null);
        await Looked();
        Same("nem hgoy jó|A1", Shown("A1") + "|" + Book.Place.Active, "one step back leaves what was typed, and shows where");
        Check(Shell.Toast!.Contains("„hgoy”", StringComparison.Ordinal) && settings.LeftWords is ["hgoy"], "it will not be done again, and that is said: " + Shell.Toast);
        Go("F20");
        await Looked();
        Check(Dots(accent) < with, $"the line under it has gone ({with} → {Dots(accent)})");
        Go("A2");
        Type("hgoy");
        Type("Hgoy");
        await Settle();
        Same("hgoy|Hgoy", Shown("A2") + "|" + Shown("A3"), "taken back once, never again");
        Type("öszesen");
        Same("összesen", Shown("A4"), "but everything else is");
        // Done again after it was taken back: then it is wanted after all.
        Shell.UndoCommand.Execute(null);
        Same("öszesen", Shown("A4"), "taken back");
        Shell.RedoCommand.Execute(null);
        await Settle();
        Check(Shown("A4") == "összesen" && settings.LeftWords is ["hgoy"], "and done again: " + string.Join(",", settings.LeftWords));
        // Typed again over what was put right: that is how it is meant.
        Go("A4");
        Type("öszesen");
        await Settle();
        Check(Shown("A4") == "öszesen" && settings.LeftWords.Contains("öszesen"), "whoever types it again wants it");
        // Later, when other things have been done since, by the menu of the cell.
        Go("A6");
        Type("Költésg 2");
        Type("12");
        Go("A6");
        ItemOf(Ribbon.CellMenu(Book), "Vissza arra, amit beírtam: Költésg")!.Command.Execute(null);
        await Settle();
        Check(Shown("A6") == "Költésg 2" && Shown("A7") == "12" && settings.LeftWords.Contains("Költésg"), "taken back later: " + Shown("A6"));
        Shell.UndoCommand.Execute(null);
        Same("Költség 2", Shown("A6"), "which is a step like any other");
        // What is no plain text is what was typed.
        Go("C1");
        foreach (var typed in new[] { "12,5", "2026.12.24", "=\"hgoy\"&1", "'töbször", "vlami@peldda.hu", "TÖBSZÖR", "AB-töbször", "jaunár 5" })
        {
            Type(typed);
        }
        Same("12,5|2026. 12. 24.|hgoy1|töbször|vlami@peldda.hu|TÖBSZÖR|AB-töbször|jaunár 5", string.Join("|", Enumerable.Range(1, 8).Select(r => Shown("C" + r))).Replace((char)160, ' '), "numbers, days, formulas, codes and addresses are left alone");
        // Into many cells at once.
        settings.LeftWords.Clear();
        Go("E1:E3");
        View.Grid.Editor.Begin("töbször", enterMode: true);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.Control);
        await Settle();
        Same("többször|többször|többször", Shown("E1") + "|" + Shown("E2") + "|" + Shown("E3"), "typed into several cells");
        Shell.UndoCommand.Execute(null);
        Same("töbször|töbször|töbször", Shown("E1") + "|" + Shown("E2") + "|" + Shown("E3"), "and back in one step");
        // F2 on a text of a file: only what is typed now is looked at.
        settings.LeftWords.Clear();
        Book.SheetsModule.ChangeSettings(s => s.LeftWords = []);
        Book.Editor.SetInput(Sheet, 9, 0, "mindne régi");
        Go("A10");
        View.Grid.Editor.Begin(null, enterMode: false);
        View.Grid.Editor.Box.Text += " vlami";
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        Same("mindne régi valami", Shown("A10"), "what was there before was not typed now");
        // Off is off.
        Book.ChangeWords(s => s.CorrectsWords = false);
        Go("A12");
        var steps = history.Position;
        Type("hgoy");
        Same(("hgoy", steps + 1), (Shown("A12"), history.Position), "turned off, nothing happens by itself");
        Book.ChangeWords(s => s.CorrectsWords = true);
        // While a recording is made, both steps are in it; on sheets that are together nothing is put right.
        Book.AddSheetCommand.Execute(null);
        await Settle(200);
        Book.ToggleTogether(Book.Book.Sheets[0]);
        await Settle(100);
        Go("K1");
        Type("hgoy");
        await Settle();
        Same("hgoy", Shown("K1"), "among sheets that are together what is typed stays");
        Book.ApartCommand.Execute(null);
    }

    // ---- 4 ----

    private async Task WordsInBoxes()
    {
        FewWordsKnown();
        await NewBook();
        var editor = View.Grid.Editor;
        Go("B2");
        editor.Begin("szép almm", enterMode: true);
        await Looked();
        Same("", string.Join(" ", WordLines.In(editor.Box)), "a word one is in the middle of has no line yet");
        editor.Box.Text = "szép almma ";
        editor.Box.CaretIndex = editor.Box.Text.Length;
        await Looked();
        Same("almma|almma", string.Join(" ", WordLines.In(editor.Box)) + "|" + string.Join(" ", WordLines.In(View.FormulaBar)), "finished, it has one, in the cell and in the bar above");
        Check(!Lined.Contains("B2", StringComparison.Ordinal), "the cell under it has none meanwhile");
        await Shot("typing");
        Check(WordLines.OpenAt(editor.Box, 7), "the menu of the word in the box");
        await Until(() => OpenMenu is not null, "it opens");
        Same("Javítás erre: alma", TextOf((MenuItem)OpenMenu!.Items[0]!), "with what it may have been");
        ((MenuItem)OpenMenu.Items[0]!).Command.Execute(null);
        CloseMenu();
        await Settle(100);
        Check(editor.Session is not null && editor.Box.Text == "szép alma " && View.FormulaBar.Text == "szép alma ", "the word is put right, and typing goes on: " + editor.Box.Text);
        Check(!WordLines.OpenAt(editor.Box, 7), "a right word has no menu");
        editor.Box.Undo();
        Same("szép almma ", editor.Box.Text, "the box itself can take it back");
        editor.Box.Text = "=almma&körrte";
        await Looked();
        Same("", string.Join(" ", WordLines.In(editor.Box)), "a formula has no words");
        editor.Cancel();
        // Notes.
        Go("C3");
        Book.NoteCommand.Execute(null);
        await Settle(200);
        var panel = (NotePanel)Book.Panel!;
        var field = All<TextBox>(View.SidePanel).First(b => AutomationProperties.GetName(b) == Loc.Get("Note_Text"));
        panel.Text = "Szép almma volt.\nVlami körrte is";
        await Looked();
        Same("almma Vlami körrte", string.Join(" ", WordLines.In(field)), "the words of a note have lines, too");
        await Shot("note", WholePanel);
        field.Focus();
        Check(WordLines.OpenAt(field, 6), "and their menu");
        await Until(() => OpenMenu is not null, "it opens");
        ((MenuItem)OpenMenu!.Items[0]!).Command.Execute(null);
        CloseMenu();
        await Settle(100);
        Same("Szép alma volt.\nVlami körrte is", panel.Text.ReplaceLineEndings("\n"), "a word of a note is put right");
        Book.ClosePanel();
        await Settle(100);
        Same("Szép alma volt.\nValami körrte is", Sheet.Notes.At(2, 2)!.Body, "and a slip by itself when the note is finished");
        Check(Shell.Toast!.Contains("Vlami → Valami", StringComparison.Ordinal), "it is said: " + Shell.Toast);
        Shell.UndoCommand.Execute(null);
        Same("Szép alma volt.\nVlami körrte is", Sheet.Notes.At(2, 2)!.Body, "one step back leaves what was typed");
        Shell.UndoCommand.Execute(null);
        Check(Sheet.Notes.IsEmpty, "and one more the time before");
        Shell.RedoCommand.Execute(null);
        // F7 goes through the notes as well.
        Fill("A1", ["almma"]);
        Go("A1");
        View.Grid.Press(Key.F7, ModifierKeys.None);
        await Until(() => ((SpellingPanel)Book.Panel!).HasWord, "F7");
        var spelling = (SpellingPanel)Book.Panel!;
        Same("almma", spelling.Word, "first the cells");
        spelling.SkipCommand.Execute(null);
        await Settle(200);
        Check(spelling.Word == "Vlami" && spelling.Where.StartsWith("A C3 cella jegyzetében", StringComparison.Ordinal) && Book.Place.Active == new CellPos(2, 2), "then the notes: " + spelling.Where);
        await Shot("note-f7", WholePanel);
        spelling.With = "Valami";
        spelling.FixCommand.Execute(null);
        await Settle(200);
        Same("körrte", spelling.Word, "the next one");
        Same("Szép alma volt.\nValami körrte is", Sheet.Notes.At(2, 2)!.Body, "put right");
        Usable("going through the words, with a note");
        Book.FinishTyping();
        Book.ClosePanel();
        // A long text: only the lines that change are asked about, and it is no slower for it.
        Go("D4");
        Book.NoteCommand.Execute(null);
        await Settle(200);
        panel = (NotePanel)Book.Panel!;
        panel.Text = string.Join("\n", Enumerable.Range(0, 1200).Select(i => $"szép almma {i}"));
        await Looked();
        var looked = host.Words.Looked;
        panel.Text += "\nkörrte";
        await Looked();
        Check(host.Words.Looked - looked <= 2, $"only the new line is looked at ({host.Words.Looked - looked})");
        field = All<TextBox>(View.SidePanel).First(b => AutomationProperties.GetName(b) == Loc.Get("Note_Text"));
        field.ScrollToEnd();
        await Shot("note-long", WholePanel);
        panel.Text = "";
        Book.ClosePanel();
        // Words on a shape.
        Book.AddShape("rect", "Szép almma is", new ShapeDress());
        Book.ShapeCommand.Execute(null);
        await Settle(200);
        await Looked();
        Check(All<TextBox>(View.SidePanel).Any(b => WordLines.In(b) is ["almma"]), "and the words of a shape");
        Book.ClosePanel();
    }

    // ---- 5 ----

    private FrameworkElement WordsBar => (FrameworkElement)View.FindName("WordsBar");

    private async Task WordsUnknown()
    {
        var words = new Matrix.Shell.TestSpelling();
        host.Spelling = words;
        await NewBook();
        Book.SheetsModule.ChangeSettings(s => s.ToldMissing = []);
        Fill("A1", ["almma", "körrte"]);
        await Looked();
        Check(!WordsBar.IsVisible && Lined.Length == 0, "whoever only looks at a workbook is not told that there is no dictionary");
        Go("A3");
        Type("12");
        await Looked();
        Check(!WordsBar.IsVisible, "nor who types numbers");
        Type("szilvva");
        await Looked();
        await Until(() => WordsBar.IsVisible, "who types words is told");
        Check(Book.WordsNotice!.Contains("magyar", StringComparison.Ordinal) && Lined.Length == 0, "for which language, and nothing has a line: " + Book.WordsNotice);
        await Shot("no-dictionary");
        ((Button)View.FindName("WordsHow")).Command.Execute(null);
        await Settle(200);
        Check(!WordsBar.IsVisible && Book.Panel is SpellingPanel { IsMissing: true }, "what can be done is told in the panel");
        Usable("no dictionary");
        Book.FinishTyping();
        Book.ClosePanel();
        Type("körrte");
        await Looked();
        Check(!WordsBar.IsVisible, "it is said once");
        await NewBook();
        Type("almma");
        await Looked();
        Check(!WordsBar.IsVisible, "and not again in another window");
        // Slips are put right without a dictionary.
        Type("hgoy");
        Same("hogy", Shown("A2"), "slips need no dictionary");
        Type("ALma");
        Same("ALma", Shown("A3"), "two capitals do: nobody could tell a name from a slip");
        // The user has installed one.
        FewWordsKnown();
        Type("szilvva");
        await Looked();
        Same("A1:almma A4:szilvva", string.Join(" ", View.Grid.Lined.Where(s => s.Word != "ALma").Select(s => $"{s.At}:{s.Word}")), "with a dictionary the lines are there");
        // A sheet in another language than the dictionary would be all red.
        Book.AddSheetCommand.Execute(null);
        await Settle(200);
        Fill("A1", [.. Enumerable.Range(0, 12).Select(i => new object[] { $"the quick brown fox {i}" })]);
        await Looked();
        Check(Book.LooksForeign && Lined.Length == 0, "a sheet in another language has none: " + Lined);
        Book.SpellingOptionsCommand.Execute(null);
        await Settle(200);
        Check(((SpellingOptionsPanel)Book.Panel!).State?.Contains("más nyelvű", StringComparison.Ordinal) == true, "and the panel tells why: " + ((SpellingOptionsPanel)Book.Panel!).State);
        await Shot("foreign", WholePanel);
        words = (Matrix.Shell.TestSpelling)host.Spelling;
        words.Words["en-US"] = [.. "the quick brown".Split(' ')];
        var options = (SpellingOptionsPanel)Book.Panel!;
        options.Language = options.Languages.First(l => l.Value == "en-US");
        await Looked();
        Check(options.State is null && View.Grid.Lined.Count == 12 && View.Grid.Lined.All(s => s.Word == "fox"), "in its own language the lines come: " + Lined);
        Book.ClosePanel();
        Book.Show(Book.Book.Sheets[0]);
        await Looked();
        Book.ChangeWords(s => s.SpellLanguage = "");
        await Looked();
        Check(View.Grid.Lined.Any(s => s.Word == "almma"), "each sheet for itself");
        // The dictionary of Windows itself, where there is one. It is only asked.
        var windows = new Matrix.Shell.WindowsSpelling();
        if (!windows.Knows("en-US"))
        {
            Note("      Windows has no English dictionary here");
            return;
        }
        host.Spelling = windows;
        Loc.Instance.SetLanguage("en");
        await NewBook();
        Type("This is a tset of words");
        Type("Everything here is right");
        Type("I paid teh bill on wensday");
        await Looked();
        Same("A1:tset", Lined, "with the dictionary of Windows");
        Same("I paid the bill on Wednesday", Shown("A3"), "and what is put right");
        Check(Ribbon.CellMenu(Book, View.Grid.Lined[0]).Items.OfType<MenuItem>().Take(5).Any(i => TextOf(i) == "Change to: test"), "and what it suggests");
        await Shot("windows");
        Loc.Instance.SetLanguage("hu");
    }

    // ---- 6 ----

    private async Task WordsOptions()
    {
        FewWordsKnown();
        await NewBook();
        Fill("A1", ["almma"]);
        Book.KeepWord("Zsuzsi");
        View.Grid.Press(Key.F7, ModifierKeys.None);
        await Settle(200);
        ((SpellingPanel)Book.Panel!).OptionsCommand.Execute(null);
        await Settle(200);
        var panel = (SpellingOptionsPanel)Book.Panel!;
        Check(panel is { Marks: true, Corrects: true, Capitals: true, State: null, HasPairs: false, HasLeft: false, HasKnown: true } && panel.Language.Value.Length == 0, "everything is on, in the language of the program");
        Usable("lines and corrections");
        Book.FinishTyping();
        await Shot("options", WholePanel);
        // Replacements of one's own.
        panel.From = "k f";
        panel.To = "Kovács Ferenc";
        panel.AddCommand.Execute(null);
        Check(panel.Problem?.Contains("egyetlen szó", StringComparison.Ordinal) == true, "only one word: " + panel.Problem);
        panel.From = "kf";
        Check(panel.Problem is null, "typing on takes the message away");
        panel.AddCommand.Execute(null);
        await Settle(100);
        Check(panel is { HasPairs: true, From: "", To: "" } && panel.Pairs[0].ToString() == "kf → Kovács Ferenc", "taken into the list");
        Go("C1");
        Type("kf és Kf");
        await Settle(250);
        Same("Kovács Ferenc és Kovács Ferenc", Shown("C1"), "and used");
        Check(Shell.Toast!.StartsWith("2 szót javítottam", StringComparison.Ordinal), "with how many: " + Shell.Toast);
        Type("KF");
        Same("KF", Shown("C2"), "but not for capitals");
        Go("C1");
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Settle(300);
        Same("kf és Kf", Shown("C1"), "taken back");
        Check(panel is { HasLeft: true } && panel.Pairs[0].IsLeft, "the panel shows what was taken back");
        await Shot("options-lists", WholePanel);
        Usable("lines and corrections, with lists");
        Book.FinishTyping();
        panel.Left = panel.LeftWords[0];
        panel.DropLeftCommand.Execute(null);
        Go("C3");
        Type("kf");
        Same("Kovács Ferenc", Shown("C3"), "wanted again");
        panel.Pair = panel.Pairs[0];
        panel.DropPairCommand.Execute(null);
        Type("kf");
        Same("kf", Shown("C4"), "deleted, it is a word like any other");
        panel.Known = "Zsuzsi";
        panel.DropKnownCommand.Execute(null);
        Fill("D1", ["Zsuzsi"]);
        await Looked();
        Check(!panel.HasKnown && Lined.Contains("D1:Zsuzsi", StringComparison.Ordinal), "a word that is no longer always right: " + Lined);
        // Two capitals, with a dictionary that knows.
        Go("E1");
        Type("ALma");
        Type("KJanos");
        Same("Alma|KJanos", Shown("E1") + "|" + Shown("E2"), "two capitals");
        panel.Capitals = false;
        Type("ALma");
        Same("ALma", Shown("E3"), "turned off");
        panel.Capitals = true;
        // Off, and on again, also in the other window.
        panel.Marks = false;
        await Looked();
        Same("", Lined, "no lines");
        panel.Marks = true;
        await Looked();
        Check(Lined.Length > 0, "lines");
        panel.Corrects = false;
        Go("G1");
        Type("hgoy");
        Same("hgoy", Shown("G1"), "nothing is put right");
        var other = host.NewWindow();
        other.ViewModel.NewCommand.Execute(null);
        await Until(() => other.ViewModel.Document is not null, "another window");
        Check(((WorkbookViewModel)other.ViewModel.Document!).SheetsModule.Settings is { CorrectsWords: false }, "the same goes for all windows");
        panel.Corrects = true;
        other.Close();
        await Settle(100);
        Loc.Instance.SetLanguage("en");
        await Settle(200);
        await Shot("options-english", WholePanel);
        Check(panel.Languages[0].Text.Contains("English", StringComparison.Ordinal), "in English: " + panel.Languages[0].Text);
        Loc.Instance.SetLanguage("hu");
        await Settle(200);
        Book.ClosePanel();
    }

    // ---- 7 ----

    /// <summary>One that takes much longer than any real one.</summary>
    private sealed class VerySlowSpelling(Matrix.Shell.ISpelling words, int wait) : Matrix.Shell.ISpelling
    {
        public bool Knows(string language) => words.Knows(language);

        public IReadOnlyList<(int Start, int Length)> Check(string language, string text)
        {
            Thread.Sleep(wait);
            return words.Check(language, text);
        }

        public IReadOnlyList<string> Suggest(string language, string word)
        {
            Thread.Sleep(wait);
            return words.Suggest(language, word);
        }
    }

    /// <summary>However slow the dictionary is, typing and scrolling are not.</summary>
    private async Task WordsNobodyWaits()
    {
        var words = FewWordsKnown();
        await NewBook();
        Book.Editor.Book.History.Run("undo.type", () =>
        {
            for (var r = 0; r < 3000; r++)
            {
                for (var c = 0; c < 6; c++)
                {
                    Book.Editor.Book.Put(Sheet, r, c, new Cell($"szép körrte {r}.{c}", null, 0));
                }
            }
        });
        await Settle(200);
        async Task<double> Scroll()
        {
            // Every step is drawn before the next one, as when a key is held down.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 60; i++)
            {
                View.Grid.ScrollTo(i * 45, 0);
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
            return clock.Elapsed.TotalMilliseconds / 60;
        }
        Book.ChangeWords(s => s.MarksWords = false);
        _ = await Scroll();
        var without = await Scroll();
        Book.ChangeWords(s => s.MarksWords = true);
        host.Spelling = new VerySlowSpelling(words, 100);
        var slow = await Scroll();
        Check(slow < Math.Max(without * 2, without + 25), $"scrolling does not wait for a dictionary that needs 100 ms for every text ({without:0.0} ms a step without lines, {slow:0.0} with them)");
        host.Spelling = words;
        View.Grid.ScrollTo(0, 0);
        await Looked();
        var known = await Scroll();
        await Looked();
        var again = await Scroll();
        Note($"      a step of scrolling: {without:0.0} ms without lines, {known:0.0} while they are looked up, {again:0.0} with all of them known");
        await Looked();
        Check(View.Grid.Lined.Count > 100, $"a screen full of lines ({View.Grid.Lined.Count})");
        Check(again < without + 15, $"and drawing them takes next to nothing ({without:0.0} ms, {again:0.0} ms)");
        // Something typed beside them does not make the lines go and come again. (Where typing has to scroll first, there are others anyway.)
        View.Grid.ScrollTo(0, 0);
        Go("H2");
        await Looked();
        Type("szép");
        while (View.Grid.IsDrawn)
        {
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
        }
        var turns = View.Grid.WordsDrawn;
        var lines = View.Grid.Lined.Count;
        await Looked();
        Check(View.Grid.Lined.Count == lines && View.Grid.WordsDrawn - turns <= 3, $"all lines are there at once after something was typed ({lines}, drawn {View.Grid.WordsDrawn - turns} times)");
        async Task<(double Cells, double Letters)> Typed()
        {
            View.Grid.ScrollTo(0, 7);
            Go("H1");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
            {
                Type("szép körrte " + i);
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
            var cells = clock.Elapsed.TotalMilliseconds / 20;
            var box = View.Grid.Editor;
            box.Begin("s", enterMode: true);
            clock.Restart();
            for (var i = 0; i < 60; i++)
            {
                box.Box.AppendText("almma ");
                box.Box.CaretIndex = box.Box.Text.Length;
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
            var letters = clock.Elapsed.TotalMilliseconds / 60;
            box.Cancel();
            return (cells, letters);
        }
        Book.ChangeWords(s => s.MarksWords = false);
        _ = await Typed();
        var plain = await Typed();
        Book.ChangeWords(s => s.MarksWords = true);
        host.Spelling = new VerySlowSpelling(words, 400);
        var lined = await Typed();
        Note($"      a cell typed: {plain.Cells:0.0} ms without lines, {lined.Cells:0.0} with them; a word in the box: {plain.Letters:0.0} and {lined.Letters:0.0}");
        Check(lined.Cells < plain.Cells + 25 && lined.Letters < plain.Letters + 25, "nor does typing, with one that needs 400 ms");
        host.Spelling = words;
        await Looked();
        // What is known is not asked again.
        var looked = host.Words.Looked;
        Go("H3");
        await Looked();
        Same(looked, host.Words.Looked, "moving about asks nothing");
        Shell.UndoCommand.Execute(null);
    }

    // ---- 8 ----

    private async Task WordsLooks()
    {
        FewWordsKnown();
        await NewBook();
        Fill("A1", ["Almma", "körrte a kosárban", "szilvva"], ["szép almma", "Költség", "nagyon szép körrte"]);
        Book.Editor.SetStyle(Sheet, [Area.Of(0, 0)], new StyleChange { Fill = 0xC00000, Color = 0xFFFFFF });
        Book.Editor.SetStyle(Sheet, [Area.Of(0, 1)], new StyleChange { Fill = 0xFFF2CC });
        Book.Editor.SetStyle(Sheet, [Area.Of(0, 2)], new StyleChange { FontSize = 8 });
        Book.Editor.SetStyle(Sheet, [Area.Of(1, 2)], new StyleChange { FontSize = 22, Bold = true });
        (_window.Width, _window.Height) = (1366, 728);
        foreach (var (theme, percent, zoom, name) in new[] { (ThemeChoice.Light, 100, 1.0, "light"), (ThemeChoice.Light, 100, 2.0, "zoom200"), (ThemeChoice.Dark, 100, 1.0, "dark"), (ThemeChoice.Neon, 100, 1.5, "neon"), (ThemeChoice.Light, 250, 1.0, "250"), (ThemeChoice.Dark, 250, 1.0, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Matrix.Shell.Appearance.ApplyTheme(theme);
            Book.Zoom = zoom;
            Go("F9");
            Go("A3");
            View.Grid.ScrollTo(0, 0);
            await Settle(250);
            await Looked();
            await Shot($"words-{name}");
            await Shot($"words-{name}-sheet", View.Grid);
            var red = Matrix.Shell.Appearance.ColorOf("MxCriticalBrush");
            var paper = Matrix.Shell.Appearance.ColorOf("MxSheetBrush");
            Check(CellPainter.Contrast(red, paper) >= 4.5 && Dots(red) > 12 && View.Grid.Lined.Count >= 3, $"{name}: the lines stand out ({CellPainter.Contrast(red, paper):0.0} : 1, {Dots(red)} points, {View.Grid.Lined.Count} words)");
            Go("B4");
            View.Grid.Editor.Begin("szép almma és ", enterMode: true);
            await Looked();
            Same("almma", string.Join(" ", WordLines.In(View.Grid.Editor.Box)), $"{name}: in the box");
            await Shot($"typing-{name}");
            View.Grid.Editor.Cancel();
            Book.SpellingOptionsCommand.Execute(null);
            await Settle(200);
            await Shot($"options-{name}");
            await Shot($"options-{name}-whole", WholePanel);
            Book.ClosePanel();
            Book.SheetsModule.ChangeSettings(s => s.ToldMissing = []);
        }
        // The bar about a missing dictionary, where there is hardly any room.
        host.Spelling = new Matrix.Shell.TestSpelling();
        Go("A5");
        Type("almma");
        await Until(() => WordsBar.IsVisible, "the bar at 250%");
        await Settle(200);
        await Shot("no-dictionary-250");
        var how = (Button)View.FindName("WordsHow");
        Check(how.TranslatePoint(new Point(how.ActualWidth, 0), View).X <= View.ActualWidth + 1 && View.Grid.ActualHeight > 40, $"it fits, and leaves room for the sheet ({View.Grid.ActualHeight:0})");
        Book.CloseWordsNoticeCommand.Execute(null);
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Matrix.Shell.Appearance.ApplyTheme(ThemeChoice.Light);
        Book.Zoom = 1;
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(200);
    }

    // ---- 9 ----

    /// <summary>What a second pair of eyes has found in the first version of all this.</summary>
    private async Task WordsReviewed()
    {
        var words = FewWordsKnown();
        await NewBook();
        var settings = Book.SheetsModule.Settings;
        // A note is finished by going to another cell, which has one as well: only the one that was written is put right.
        Book.Editor.SetNote(Sheet, new CellPos(1, 7), "hgoy régi, öszesen");
        Go("H1");
        Book.NoteCommand.Execute(null);
        await Settle(200);
        ((NotePanel)Book.Panel!).Text = "alma vlami";
        Go("H2");
        await Settle(200);
        Same("alma valami|hgoy régi, öszesen", Sheet.Notes.At(0, 7)!.Body + "|" + Sheet.Notes.At(1, 7)!.Body, "the note that was written is put right, and no other");
        Go("H5");
        await Settle(100);
        ((NotePanel)Book.Panel!).Text = "vlami";
        Go("H6");
        await Settle(200);
        Same("valami", Sheet.Notes.At(4, 7)!.Body, "also when one goes on to a cell without a note");
        // Written again in a note it is meant, as in a cell.
        Go("H5");
        await Settle(100);
        ((NotePanel)Book.Panel!).Text = "vlami";
        Book.ClosePanel();
        await Settle(100);
        Check(Sheet.Notes.At(4, 7)!.Body == "vlami" && settings.LeftWords.Contains("vlami"), "written again, it stays: " + Shell.Toast);
        // Going on with a word that was put in is no complaint about it.
        Book.ChangeWords(s =>
        {
            s.LeftWords.Clear();
            s.WordPairs = ["kov\tKovács", "kf\tKovács Ferenc", "Zsuzsi\tNagy Zsuzsanna"];
        });
        Go("A1");
        Type("Kov");
        Go("A1");
        View.Grid.Editor.Begin(null, enterMode: false);
        View.Grid.Editor.Box.Text += " János";
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        Type("kov");
        Same("Kovács János|Kovács", Shown("A1") + "|" + Shown("A2"), "going on in the cell turns nothing off");
        Type("kf");
        Go("A3");
        Type("bankfiók");
        Type("kf");
        Same("bankfiók|Kovács Ferenc", Shown("A3") + "|" + Shown("A4"), "nor does another word that has the same letters in it");
        Go("A4");
        Type("kf nem jó");
        Check(Shown("A4") == "kf nem jó" && Shell.Toast!.Contains("„kf”", StringComparison.Ordinal), "typed again it is meant, and that is said: " + Shell.Toast);
        // A word that is always right is not a slip either; what the user wants replaced is.
        Book.KeepWord("Töbször");
        Book.KeepWord("zsuzsi");
        Go("A6");
        Type("töbször");
        Type("zsuzsi");
        Same("töbször|Nagy Zsuzsanna", Shown("A6") + "|" + Shown("A7"), "always right means just that");
        // What somebody types does not draw the lines of the sheet again and again.
        Fill("C1", [.. Enumerable.Range(0, 20).Select(i => new object[] { "szép almma", "szép körrte" })]);
        await Looked();
        Go("F1");
        View.Grid.Editor.Begin("s", enterMode: true);
        await Looked();
        var drawn = View.Grid.WordsDrawn;
        for (var i = 0; i < 15; i++)
        {
            View.Grid.Editor.Box.AppendText("almma ");
            View.Grid.Editor.Box.CaretIndex = View.Grid.Editor.Box.Text.Length;
            await Settle(20);
        }
        Check(View.Grid.WordsDrawn - drawn <= 1, $"typing 15 words draws the lines of the sheet {View.Grid.WordsDrawn - drawn} times");
        View.Grid.Editor.Cancel();
        // The bar above, when nobody types: a suggestion goes into the cell, and a locked cell has none.
        Go("C1");
        await Looked();
        Same("almma", string.Join(" ", WordLines.In(View.FormulaBar)), "the bar shows the line as well");
        WordLines.OpenAt(View.FormulaBar, 7);
        await Until(() => OpenMenu is not null, "with its menu");
        ((MenuItem)OpenMenu!.Items[0]!).Command.Execute(null);
        CloseMenu();
        await Settle(100);
        Same("szép alma|szép alma", Shown("C1") + "|" + View.FormulaBar.Text, "which puts the cell right");
        Go("C2");
        Book.Editor.Protect(Sheet, Permissions.None);
        await Looked();
        Check(WordLines.In(View.FormulaBar).Count == 0 && !WordLines.OpenAt(View.FormulaBar, 7), "of a locked cell the bar has no line and no menu");
        Shell.UndoCommand.Execute(null);
        // Letters one below the other have no line, but the menu of the keyboard has the word.
        Fill("E1", ["almma"]);
        Book.Editor.SetStyle(Sheet, [Area.Of(0, 4)], new StyleChange { Rotation = 255 });
        Go("E1");
        await Looked();
        Check(Book.SpokenPlace.Contains("almma", StringComparison.Ordinal) && Book.FirstWrong(new CellPos(0, 4)) is { Word: "almma" }, "stacked letters");
        // Several cells at once, and the way back later.
        Book.ChangeWords(s => s.LeftWords.Clear());
        Go("G1:G3");
        View.Grid.Editor.Begin("hgoy", enterMode: true);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.Control);
        Go("G9");
        Type("más");
        Go("G2");
        ItemOf(Ribbon.CellMenu(Book), "Vissza arra, amit beírtam: hgoy")!.Command.Execute(null);
        await Settle(100);
        Same("hgoy|hgoy|hgoy", Shown("G1") + "|" + Shown("G2") + "|" + Shown("G3"), "all of them have it back");
        // Rows put in above: what stands at the old place now was never put right.
        Book.ChangeWords(s => s.LeftWords.Clear());
        Go("I2");
        Type("hgoy");
        Book.Editor.InsertRows(Sheet, 0, 1);
        Fill("I2", ["hogy"]);
        Go("I2");
        Check(ItemOf(Ribbon.CellMenu(Book), "Vissza arra, amit beírtam: hgoy") is null, "a word at the old place has nothing to go back to");
        // A rule given to the cell since: it is told why it cannot be.
        Go("J5");
        Type("hgoy");
        Book.Editor.SetCheck(Sheet, null, [Area.Of(4, 9)], new CheckDraft(CheckKind.List) { Items = ["hogy", "más"] });
        Go("J5");
        var errors = host.UnexpectedErrors;
        ItemOf(Ribbon.CellMenu(Book), "Vissza arra, amit beírtam: hgoy")!.Command.Execute(null);
        await Settle(100);
        Check(Shown("J5") == "hogy" && host.UnexpectedErrors == errors, "a rule that does not let it back is told: " + Shell.Toast);
        // Another language of the program is another dictionary: what was found out with the old one does not count.
        words.Words["en-US"] = ["the"];
        await NewBook();
        Fill("A1", [.. Enumerable.Range(0, 14).Select(i => new object[] { $"alma és körte {i}" })]);
        Fill("C1", ["almma"]);
        await Looked();
        Check(!Book.LooksForeign && Lined == "C1:almma", "in Hungarian: " + Lined);
        Loc.Instance.SetLanguage("en");
        await Looked();
        Check(Book.LooksForeign && Lined.Length == 0, "with the English dictionary it is foreign");
        Loc.Instance.SetLanguage("hu");
        await Looked();
        Same("C1:almma", Lined, "and back again it is not");
        // A dictionary that does not answer is not one that has no suggestion.
        host.Spelling = new VerySlowSpelling(words, 2500);
        var busy = Ribbon.CellMenu(Book, Book.FirstWrong(new CellPos(0, 2)) ?? new WordSpot(new CellPos(0, 2), "almma", 0, "almma"));
        Check(TextOf((MenuItem)busy.Items[0]!).Contains("nem válaszolt", StringComparison.Ordinal), "one that is busy: " + TextOf((MenuItem)busy.Items[0]!));
        host.Spelling = words;
        // Settings somebody has spoiled by hand.
        var spoiled = System.Text.Json.JsonSerializer.Deserialize<SheetsSettings>("""{"KnownWords":null,"LeftWords":["a",null],"WordPairs":null,"ToldMissing":null,"SpellLanguage":null,"FillLists":null}""")!;
        Check(spoiled is { KnownWords.Count: 0, LeftWords: ["a"], WordPairs.Count: 0, ToldMissing.Count: 0, SpellLanguage.Length: 0, FillLists.Count: 0 }, "nothing where a list should be is an empty list");
        Book.ChangeWords(s => s.SpellLanguage = "xx-YY");
        await Looked();
        Same("C1:almma", Lined, "a language nobody knows is that of the program");
    }
}
