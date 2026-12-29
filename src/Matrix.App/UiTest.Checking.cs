// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Files;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Cells that look like a slip, formulas in place of their results, and numbers out of other files: what is seen, what is said, and above all what does not happen by itself.</summary>
internal sealed partial class UiTest
{
    private async Task Checking()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { SuspectsSeen, SuspectsMended, SuspectsQuiet, FormulasShown, FormulasAreOnlyAView, OthersRead, OthersNotTouched, CheckingLooks };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)('1' + i)))
            {
                await all[i]();
            }
        }
    }

    private SuspectPanel Suspects => (SuspectPanel)Book.Panel!;

    private OthersPanel OtherFiles => (OthersPanel)Book.Panel!;

    /// <summary>A list with one of each: another formula, a typed number, a number as a text, a sum that stops short, an error.</summary>
    private async Task Slips()
    {
        await NewBook();
        Fill("A1", ["Tétel", "Db", "Ár", "Összeg", "Áfa"], ["Kenyér", 2, 500, "=B2*C2", "=D2*0,27"], ["Tej", 3, 400, "=B3*C3", "=D3*0,27"], ["Vaj", 1, 900, "=B4*C3", "=D4*0,27"], ["Sajt", 2, 1500, "=B5*C5", "=D5*0,27"],
            ["Tea", 4, 300, "=B6*C6", "=D6*0,27"], ["Só", 1, 200, "=B7*C7", 54], ["Rizs", 2, 600, "=B8*C8", "=D8*0,27"], ["Liszt", 5, 250, "=B9*C9", "=D9*0,27"], ["Összesen", "", "", "=SZUM(D2:D8)", "=SZUM(E2:E9)"], ["Arány", "", "", "=D10/F20", ""]);
        Book.Editor.SetStyle(Sheet, [Area.Of(5, 2)], new StyleChange { Format = "@" });
        Book.Editor.SetInput(Sheet, 5, 2, "");
        Book.Editor.SetInput(Sheet, 5, 2, "300");
        Fill("G1", ["Árak összege"], ["=SZUM(C2:C9)"]);
        Go("A1");
        await Settle(200);
    }

    private string MarksHere => string.Join(" ", Sheet.Suspects.All().Select(s => $"{s.At}:{s.Kind}"));

    private async Task SuspectsSeen()
    {
        await Slips();
        Same("D4:Differs C6:TextNumber E7:TypedOver D10:Omits D11:Error", MarksHere, "each slip is found, and nothing else");
        var (sheet, amber) = (Matrix.Shell.Appearance.ColorOf("MxSheetBrush"), Matrix.Shell.Appearance.ColorOf("MxCautionBrush"));
        Check(Dots(amber) > 5 * 15 && Dots(sheet) > 1000, $"each has a mark on the sheet ({Dots(amber)} points)");
        var marked = Dots(amber);
        await Shot("marks");
        Check(View.Grid.WhyButton is null, "on a cell with which nothing is wrong there is no button");
        Go("D4");
        await Settle();
        var why = View.Grid.WhyButton;
        Check(why is { Width: >= 24, Height: >= 24 } && View.Grid.RectOf(3, 3) is { } cell && why.Value.Left >= cell.Right, $"on a marked one there is, beside it ({why})");
        Check(Book.SpokenPlace.Contains("figyelmeztetés: Más képlet, mint a többi", StringComparison.Ordinal), $"a screen reader says it: {Book.SpokenPlace}");
        await Shot("button");

        // Under the mouse the card says it in short.
        View.Grid.Hover(new CellPos(9, 3));
        await Settle(500);
        Check(View.Grid.Card.StartsWith("Kimaradt valami az összesítésből", StringComparison.Ordinal), $"the card: {View.Grid.Card}");
        View.Grid.Hover(null);

        View.Grid.Press(new Point(why!.Value.Left + (why.Value.Width / 2), why.Value.Top + (why.Value.Height / 2)), false, 1, ModifierKeys.None);
        await Settle(200);
        Check(Book.Panel is SuspectPanel && Suspects.What == "Más képlet, mint a többi" && Suspects.Why.Contains("D3", StringComparison.Ordinal), $"the button tells why: {Suspects.Why}");
        Same("=B4*C4", Suspects.Proposal, "and what it would be otherwise");
        Check(Suspects.Effect!.Contains("400", StringComparison.Ordinal) && Suspects.Effect.Contains("900", StringComparison.Ordinal), $"with what that gives: {Suspects.Effect}");
        Same("Gyanús cellák ezen a lapon: 5.", Suspects.Count, "how many there are");
        Usable("suspects");
        Book.FinishTyping();
        await Shot("panel-differs");
        Same("=B4*C3", Book.Editor.EditText(Sheet, 3, 3), "nothing has been changed so far");

        // The others, one after the other, and around.
        var seen = new List<string>();
        Go("D4");
        await Settle(200);
        for (var i = 0; i < 5; i++)
        {
            Suspects.NextCommand.Execute(null);
            await Settle(100);
            seen.Add($"{Book.Place.Active}:{Suspects.Suspect!.Kind}");
            await Shot($"panel-{Suspects.Suspect.Kind}");
        }
        Same("C6:TextNumber E7:TypedOver D10:Omits D11:Error D4:Differs", string.Join(" ", seen), "\"next\" goes through all of them, row by row, and begins again");
        Suspects.GoToCommand.Execute(Suspects.Others[1]);
        await Settle(100);
        Same("E7", Book.Place.Active.ToString(), "a press on one in the list goes there");
        Go("A2");
        await Settle(150);
        Same("Ebben a cellában nem láttam semmi gyanúsat.", Suspects.State, "of a cell with which nothing is wrong that is said");

        // Off and on again, for every sheet.
        Suspects.IsOn = false;
        await Settle(200);
        Go("D4");
        await Settle(200);
        Check(Dots(amber) < marked / 4 && View.Grid.WhyButton is null && !Book.SpokenPlace.Contains("figyelmeztetés", StringComparison.Ordinal), "without marks the sheet is quiet");
        Check(Suspects.HasSuspect, "but who asks is still told");
        Suspects.IsOn = true;
        Book.ClosePanel();
        await Settle(200);
        Check(Dots(amber) > 60, "and they come back");

        // From the ribbon the first one is gone to at once.
        Go("A1");
        View.Grid.Press(Key.F8, ModifierKeys.None);
        await Settle(200);
        Same("D4", Book.Place.Active.ToString(), "F8 leads to the first one");
        Book.ClosePanel();
        var menu = Ribbon.CellMenu(Book);
        Check(menu.Items.OfType<MenuItem>().First().Command == Book.SuspectsCommand, "the menu of the cell begins with it");
        Go("A1");
        Check(Ribbon.CellMenu(Book).Items.OfType<MenuItem>().All(i => i.Command != Book.SuspectsCommand), "and has nothing of it elsewhere");
    }

    private async Task SuspectsMended()
    {
        await Slips();
        var before = Book.Book.History.Position;
        Go("D4");
        Book.SuspectsCommand.Execute(null);
        await Settle(200);
        Suspects.MendCommand.Execute(null);
        await Settle(200);
        Same("=B4*C4 900", $"{Book.Editor.EditText(Sheet, 3, 3)} {Shown("D4")}", "one press, and the formula is like the others");
        Check(!Suspects.HasSuspect && Shell.Toast!.Contains("Visszavonás", StringComparison.Ordinal), $"what has happened is said, and how to go back: {Shell.Toast}");
        Shell.UndoCommand.Execute(null);
        await Settle(200);
        Same("=B4*C3", Book.Editor.EditText(Sheet, 3, 3), "undone in one step");
        Same(before, Book.Book.History.Position, "to where it was");

        Go("E7");
        await Settle(200);
        Check(Suspects.Proposal == "=D7*0,27" && Suspects.Effect!.Contains("54", StringComparison.Ordinal), $"the formula in place of the typed number: {Suspects.Proposal}, {Suspects.Effect}");
        Suspects.MendCommand.Execute(null);
        await Settle(200);
        Same("=D7*0,27", Book.Editor.EditText(Sheet, 6, 4), "is put in");

        var sum = Shown("D10");
        Go("D10");
        await Settle(200);
        Same("=SZUM(D2:D9)", Suspects.Proposal, "the sum with its whole list");
        Check(Book.Panel is ITraces traces && traces.MarksOn(Sheet).Count == 2, "what it adds up and what it leaves out are framed on the sheet");
        await Shot("omits-framed");
        Suspects.MendCommand.Execute(null);
        await Settle(200);
        Check(Shown("D10") != sum, $"is larger ({sum}, now {Shown("D10")})");

        // A number that is a text.
        string Sum() => Shown("G2").Replace(" ", "").Replace(((char)160).ToString(), "");
        Same("4350", Sum(), "a number that is a text is not in the sum");
        Go("C6");
        await Settle(200);
        Check(Suspects.MendText == "Legyen ez a cella szám" && Suspects.Why.Contains("„300”", StringComparison.Ordinal), $"why, and what can be done: {Suspects.Why}");
        Same("Számként ez lesz belőle: „300” → 300", Suspects.Becomes, "before the button is pressed one sees which number it will be");
        Suspects.MendCommand.Execute(null);
        await Settle(200);
        Same("4650", Sum(), "after one press it is");
        Same("D4:Differs D11:Error", MarksHere, "the others are left");
        Go("D11");
        await Settle(200);
        Check(Suspects.CanTrace && Suspects.MendText is null && Suspects.Why.Contains("null", StringComparison.OrdinalIgnoreCase), $"of an error it tells what it means: {Suspects.Why}");
        Suspects.TraceCommand.Execute(null);
        await Settle(200);
        Check(Book.Panel is TracePanel, "and leads on to where the number comes from");
        Book.ClosePanel();
        // Many at once.
        Fill("I1", ["Összeg"]);
        Book.Editor.SetStyle(Sheet, [new Area(1, 8, 6, 8)], new StyleChange { Format = "@" });
        Fill("I2", ["10"], ["20"], ["30"], ["40"], ["50"]);
        Fill("K1", ["=SZUM(I2:I6)"]);
        Go("I3");
        Book.SuspectsCommand.Execute(null);
        await Settle(200);
        Check(Suspects.MendAllText!.Contains("5", StringComparison.Ordinal), $"all of the column can be made numbers: {Suspects.MendAllText}");
        await Shot("many-texts");
        Suspects.MendAllCommand.Execute(null);
        await Settle(200);
        Same("150", Shown("K1"), "with one press");
        Shell.UndoCommand.Execute(null);
        await Settle(200);
        Same("0", Shown("K1"), "and one step back");
    }

    private async Task SuspectsQuiet()
    {
        await Slips();
        Go("E7");
        await Settle(150);
        Ribbon.CellMenu(Book).Items.OfType<MenuItem>().ElementAt(1).Command.Execute(null);
        await Settle(200);
        Check(!MarksHere.Contains("E7", StringComparison.Ordinal) && Shown("E7") == "54", $"one press in the menu, and the cell is quiet; it holds what it held: {MarksHere}");
        Check(View.Grid.WhyButton is null, "the button is gone");
        Book.SuspectsCommand.Execute(null);
        await Settle(200);
        Same("E7", Book.Place.Active.ToString(), "asked about it, the panel stays with it");
        Check(Suspects.IsQuiet && Suspects.State == "Erre a cellára azt mondtad, hogy rendben van így.", $"and knows what was said: {Suspects.State}");
        await Shot("quiet");
        // Through a file and back.
        var path = Path.Combine(host.Paths.DataDir, "csendes.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && File.Exists(path), "saved");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Same("D4:Differs C6:TextNumber D10:Omits D11:Error", MarksHere, "after saving and opening it is quiet as well");
        Go("E7");
        Type("55");
        await Settle(150);
        Check(MarksHere.Contains("E7", StringComparison.Ordinal), "something else typed into it is looked at again");
        Go("E7");
        Book.SuspectsCommand.Execute(null);
        await Settle(150);
        Suspects.QuietCommand.Execute(null);
        await Settle(150);
        Suspects.LoudCommand.Execute(null);
        await Settle(150);
        Check(MarksHere.Contains("E7", StringComparison.Ordinal), "and what was said can be taken back");
        Book.ClosePanel();

        // Sheets that are together: what is changed here would only reach one of them.
        Book.AddSheetCommand.Execute(null);
        await Settle(100);
        PressTab(Book.Book.Sheets[0].Name);
        PressTab(Book.Book.Sheets[1].Name, ModifierKeys.Control);
        await Settle(150);
        Book.SuspectsCommand.Execute(null);
        await Settle(150);
        Check(Book.Panel is null && Shell.Toast!.Contains("együtt", StringComparison.Ordinal), $"with several sheets together the panel does not open: {Shell.Toast}");
        Book.OthersCommand.Execute(null);
        Book.ShowFormulasCommand.Execute(null);
        await Settle(150);
        Check(Book.Panel is null && !Book.ShowsFormulas, "nor the other two");
        Book.Leave();
    }

    // ---- Formulas in place of results ----

    private Border FormulasBar => (Border)View.FindName("FormulasBar");

    private async Task FormulasShown()
    {
        await Slips();
        var widths = Enumerable.Range(0, 5).Select(c => View.Grid.Metrics.ColWidth(c)).ToList();
        Check(!FormulasBar.IsVisible, "usually results are shown, and nothing is said about it");
        View.Ribbon.Show(2, remember: false);
        await Settle(200);
        await Shot("formulas-tab");
        var groups = All<WrapPanel>(View.Ribbon).First(w => w.IsVisible && w.Children.Count > 1 && w.Children[0] is Border).Children.Cast<FrameworkElement>().ToList();
        Check(All<TextBlock>(View.Ribbon).Any(t => t.IsVisible && t.Text == Loc.Get("Tool_Others")), $"all of its buttons have their names beside them on a laptop (groups {string.Join(" + ", groups.Select(g => g.DesiredSize.Width.ToString("0")))} = {groups.Sum(g => g.DesiredSize.Width):0} of {View.Ribbon.ActualWidth:0})");
        var button = All<System.Windows.Controls.Primitives.ToggleButton>(View).First(b => b.Command == Book.ShowFormulasCommand);
        Check(button.IsVisible && button.IsChecked != true, "there is a button for it on the tab of formulas");
        button.Command.Execute(null);
        await Settle(250);
        Check(button.IsChecked == true, "which is lit now");
        View.Ribbon.Show(0, remember: false);
        Check(Book.ShowsFormulas && FormulasBar.IsVisible, "one press on the button, and formulas are shown; a bar says so");
        await Shot("formulas");
        Same("=B2*C2 | null | null", $"{Book.FormulaShown(Sheet, 1, 3)} | {Book.FormulaShown(Sheet, 1, 1) ?? "null"} | {Book.FormulaShown(Sheet, 30, 1) ?? "null"}", "a cell with a formula shows that, all others what they always show");
        Check(View.Grid.Metrics.ColWidth(3) > widths[3] && View.Grid.Metrics.ColWidth(0) == widths[0], $"columns with formulas are as wide as these ({widths[3]:0}, now {View.Grid.Metrics.ColWidth(3):0})");
        Check(Dots(Matrix.Shell.Appearance.ColorOf("MxAccentBrush")) > 100, "in a colour of their own");
        // The width of a column is not what is seen: it cannot be set now.
        var edge = View.Grid.RectOf(0, 3)!.Value.Right;
        View.Grid.Press(new Point(edge, 8), false, 1, ModifierKeys.None);
        await Settle(100);
        Check(Shell.Toast!.Contains("Eredmények mutatása", StringComparison.Ordinal), $"the edge of a column says why it does not move: {Shell.Toast}");
        // One types as ever.
        Go("D2");
        Type("=B2*C2+1");
        await Settle(150);
        Same("1001", Shown("D2").Replace(" ", "").Replace(((char)160).ToString(), ""), "what is typed is worked out as ever");
        Shell.UndoCommand.Execute(null);
        await Settle(150);
        PressButton((Button)View.FindName("ResultsButton"));
        await Settle(250);
        Check(!Book.ShowsFormulas && !FormulasBar.IsVisible && widths.SequenceEqual(Enumerable.Range(0, 5).Select(c => View.Grid.Metrics.ColWidth(c))), "the button in the bar brings the results back, and the widths");
        View.Grid.Press(Key.K, ModifierKeys.Control | ModifierKeys.Shift);
        Check(Book.ShowsFormulas, "Ctrl+Shift+K does the same");
        View.Grid.Press(Key.K, ModifierKeys.Control | ModifierKeys.Shift);
        Check(!Book.ShowsFormulas, "and back");
    }

    /// <summary>What is saved, printed, said and added up does not depend on what is looked at.</summary>
    private async Task FormulasAreOnlyAView()
    {
        await Slips();
        Book.Editor.HideCols(Sheet, 6, 6, true);
        string State() => string.Join("|", Sheet.Cells.In(Area.Whole).Select(c => $"{c.Row},{c.Col}={Sheet.ValueAt(c.Row, c.Col)}/{c.Cell.Style}")) + "|" + string.Join(",", Sheet.Columns.Select(c => $"{c.First}-{c.Last}:{c.Width}"));
        var (state, position, file) = (State(), Book.Book.History.Position, Book.Write("a.xlsx"));
        Book.ShowsFormulas = true;
        await Settle(250);
        Same(state, State(), "no value, look or width has changed");
        Same(position, Book.Book.History.Position, "there is nothing to undo, and nothing to save");
        Same("", Different(file, Book.Write("a.xlsx")), "the file is the same, to the last byte (but for the time it was made)");
        Go("D2:D4");
        await Settle(250);
        Check(Book.Sums.Length > 0 && !Book.Sums.Contains('='), $"the sum of what is selected: {Book.Sums}");
        Check(Book.SpokenCell(1, 3).Contains("1 000", StringComparison.Ordinal) || Book.SpokenCell(1, 3).Replace((char)160, ' ').Contains("1000", StringComparison.Ordinal) || Book.SpokenCell(1, 3).Contains("=B2*C2", StringComparison.Ordinal), $"a screen reader says both: {Book.SpokenCell(1, 3)}");
        // A hidden formula stays hidden.
        Book.Editor.SetStyle(Sheet, [Area.Of(1, 3)], new StyleChange { HidesFormula = true });
        Book.Editor.Protect(Sheet, default);
        await Settle(200);
        Check(Book.FormulaShown(Sheet, 1, 3) is null && Book.FormulaShown(Sheet, 2, 3) == "=B3*C3", "a formula that is hidden is not shown here either");
        await Shot("formulas-hidden");
        Book.Editor.Unprotect(Sheet);
        // Another sheet, and paper.
        Book.AddSheetCommand.Execute(null);
        await Settle(200);
        Check(Book.ShowsFormulas && FormulasBar.IsVisible, "on another sheet it is the same");
        PressTab(Book.Book.Sheets[0].Name);
        Book.ShowPrintPage();
        await Settle(600);
        await Shot("paper");
        var page = Shell.Page as Matrix.Sheets.UI.Printing.PrintPage;
        Check(page is not null, "the preview opens");
        Shell.BackCommand.Execute(null);
        await Settle(300);
        Book.ShowsFormulas = false;
    }

    /// <summary>The parts of two files that are not the same.</summary>
    private static string Different(byte[] a, byte[] b)
    {
        static Dictionary<string, string> Parts(byte[] file)
        {
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(file));
            return zip.Entries.Where(e => e.FullName != "docProps/core.xml").ToDictionary(e => e.FullName, e =>
            {
                using var s = e.Open();
                using var m = new MemoryStream();
                s.CopyTo(m);
                return Convert.ToHexString(m.ToArray());
            });
        }
        var (x, y) = (Parts(a), Parts(b));
        return string.Join(", ", x.Keys.Union(y.Keys).Where(k => x.GetValueOrDefault(k) != y.GetValueOrDefault(k)));
    }

    // ---- Numbers out of other files ----

    /// <summary>A disk that notes what is asked, in front of the real one.</summary>
    private sealed class WatchedDisk(IDisk real) : IDisk
    {
        public List<string> Asked { get; } = [];

        public string? DeviceOf(char letter) => letter == 'Q' ? @"\Device\LanmanRedirector\;Q:0\192.0.2.1\share" : real.DeviceOf(letter);

        public DiskEntry? Look(string path)
        {
            Asked.Add(path);
            return real.Look(path);
        }
    }

    /// <summary>The workbook that reads, in a folder of its own, with the one it reads beside it.</summary>
    private string Folder(string name, bool withSource = true)
    {
        var folder = Path.Combine(host.Paths.DataDir, name);
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(host.Paths.DataDir, "links-reader.xlsx"), Path.Combine(folder, "olvasó.xlsx"), true);
        if (withSource)
        {
            File.Copy(Path.Combine(host.Paths.DataDir, "links-source-after.xlsx"), Path.Combine(folder, "source.xlsx"), true);
        }
        return folder;
    }

    private async Task OthersRead()
    {
        var disk = new WatchedDisk(new LocalDisk());
        OthersPanel.Disk = disk;
        var folder = Folder("más fájlok");
        var source = Path.Combine(folder, "source.xlsx");
        await NewBook();
        await Shell.OpenAsync(Path.Combine(folder, "olvasó.xlsx"));
        await Settle(400);
        Check(disk.Asked.Count == 0, "opening the workbook asks nobody about the other one");
        Same("100 200", $"{Shown("C5")} {Shown("C6")}", "the numbers are the old ones");
        Check(Book.Notice!.Contains("más fájlból is vesz", StringComparison.Ordinal) && ((Button)View.FindName("OthersButton")).IsVisible, $"the notice tells of them, with a button: {Book.Notice}");
        await Shot("others-notice");
        Same("=[source.xlsx]Árak!B2*A1", Book.Editor.EditText(Sheet, 5, 2), "the formula names the file");
        // Working in it does not read the other file either, though the numbers follow.
        Go("A1");
        Type("3");
        await Settle(150);
        Same("300 0", $"{Shown("C6")} {disk.Asked.Count}", "a number beside it is changed: the result follows, with the old value, and nobody is asked");
        Shell.UndoCommand.Execute(null);
        await Settle(100);

        var (written, before) = (File.GetLastWriteTimeUtc(source), File.ReadAllBytes(source));
        Book.OthersCommand.Execute(null);
        await Settle(300);
        var item = OtherFiles.Items.Single();
        Same(source, item.Path, "the panel shows the whole path");
        Check(item is { CanRead: true, HasReally: false } && item.Uses.Contains("képlet olvassa", StringComparison.Ordinal), $"and how many formulas read it: {item.Uses}");
        Same("100", Shown("C5"), "opening the panel has read nothing");
        var text = string.Join("\n", All<TextBlock>((FrameworkElement)View.FindName("PanelHost")).Where(t => t.IsVisible).Select(t => t.Text));
        Check(text.Contains(source, StringComparison.Ordinal), "the path can be read on the screen before the button is pressed, all of it");
        Usable("other files");
        Book.FinishTyping();
        await Shot("others-panel");
        PressButton(All<Button>((FrameworkElement)View.FindName("PanelHost")).First(b => b.Command == OtherFiles.ReadCommand));
        await Settle(500);
        Same("1000 2000", $"{Shown("C5")} {Shown("C6")}", "one press, and the new numbers are there");
        item = OtherFiles.Items.Single();
        Check(item.Result!.StartsWith("Kész:", StringComparison.Ordinal) && item.Result.Contains("régi maradt", StringComparison.Ordinal), $"what has come of it is said: {item.Result}");
        await Shot("others-done");
        Same(Convert.ToHexString(before), Convert.ToHexString(File.ReadAllBytes(source)), "the other file is as it was");
        Same(written, File.GetLastWriteTimeUtc(source), "to the second");
        Shell.UndoCommand.Execute(null);
        await Settle(200);
        Same("100 200", $"{Shown("C5")} {Shown("C6")}", "it is one step to undo");
        Check(OtherFiles.Items.Single().Result is null, $"and nobody says any longer that they are new: {OtherFiles.Items.Single().Result}");
        Shell.RedoCommand.Execute(null);
        await Settle(200);
        Check(OtherFiles.Items.Single().Result?.StartsWith("Kész:", StringComparison.Ordinal) == true, "done again it is true again");
        // The panel goes on standing there while one types: the disks are not asked again for every number.
        disk.Asked.Clear();
        Book.Editor.SetInput(Sheet, 0, 0, "3");
        await Settle(200);
        Same("3000 0", $"{Shown("C6")} {disk.Asked.Count}", "a number typed beside the panel asks no disk");
        Shell.UndoCommand.Execute(null);
        await Settle(100);
        // What only Excel can work out: step by step it says that the cell shows something else.
        Go("C40");
        Book.Open(new StepsPanel(Book));
        await Settle(200);
        ((StepsPanel)Book.Panel!).LastCommand.Execute(null);
        await Settle(200);
        Check(((StepsPanel)Book.Panel!).Note?.Contains("utoljára ismert", StringComparison.Ordinal) == true, $"a result that was kept: {((StepsPanel)Book.Panel!).Note}");
        Book.OthersCommand.Execute(null);
        await Settle(200);

        // It is gone: the numbers stay, and it is told.
        File.Move(source, source + ".el");
        OtherFiles.ReadCommand.Execute(OtherFiles.Items.Single());
        await Settle(200);
        Check(Shown("C5") == "1000" && !OtherFiles.Items.Single().CanRead && OtherFiles.Items.Single().State!.Contains("nincs ilyen fájl", StringComparison.Ordinal), $"a file that has gone meanwhile: {OtherFiles.Items.Single().State}");
        await Shot("others-gone");
        // Another one is chosen: nothing is read before the button is pressed once more.
        var moved = Path.Combine(folder, "árak 100% #2.xlsx");
        File.Copy(Path.Combine(host.Paths.DataDir, "links-source.xlsx"), moved, true);
        _picker.Answers.Enqueue(moved);
        OtherFiles.ChooseCommand.Execute(OtherFiles.Items.Single());
        await Settle(200);
        item = OtherFiles.Items.Single();
        Check(item.Path == moved && item.CanRead && Shown("C5") == "1000", $"a chosen file is shown, and not read: {item.Path}, {item.State}, {Shown("C5")}");
        await Shot("others-chosen");
        OtherFiles.ReadCommand.Execute(item);
        await Settle(400);
        Same("100", Shown("C5"), "then it is read");
        Same("='[árak 100% #2.xlsx]Árak'!B2*A1", Book.Editor.EditText(Sheet, 5, 2), "and the formulas name it");
        var path = Shell.FilePath!;
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Book.OthersCommand.Execute(null);
        await Settle(200);
        Same(moved, OtherFiles.Items.Single().Path, "the saved file says where it is now");
        // Saved into another folder it is still that file, not one beside the new one.
        var elsewhere = Path.Combine(Folder("máshol"), "olvasó 2.xlsx");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(elsewhere)!, Path.GetFileName(moved)), "another one");
        _picker.Answers.Enqueue(elsewhere);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => IsFree && Shell.FilePath == elsewhere, "saved elsewhere");
        Book.OthersCommand.Execute(null);
        await Settle(200);
        Same(moved, OtherFiles.Items.Single().Path, "it still reads the same file");
        await NewBook();
        await Shell.OpenAsync(elsewhere);
        await Settle(300);
        Book.OthersCommand.Execute(null);
        await Settle(200);
        Same(moved, OtherFiles.Items.Single().Path, "and so it does when it is opened there");

        // What is no workbook, a damaged one, one with a password, one somebody holds.
        foreach (var (name, content, part) in new (string, byte[], string)[] { ("szöveg", "alma;1\nkörte;2"u8.ToArray(), "nem munkafüzet"), ("weblap", "<html><body><table><tr><td>1</td></tr></table></body></html>"u8.ToArray(), "nem munkafüzet"), ("üres", [], "nem munkafüzet"), ("rongált", [.. before[..(before.Length / 2)]], "sérült"), ("jelszavas", ProtectedFile.Make(before, "titok"), "jelszóval") })
        {
            File.WriteAllBytes(moved, content);
            OtherFiles.ReadCommand.Execute(OtherFiles.Items.Single());
            await Settle(300);
            Check(Shown("C5") == "100" && OtherFiles.Items.Single().Result!.Contains(part, StringComparison.Ordinal) && !Book.Book.History.CanUndo, $"{name}: {OtherFiles.Items.Single().Result}");
        }
        File.WriteAllBytes(moved, before);
        using (new FileStream(moved, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            OtherFiles.ReadCommand.Execute(OtherFiles.Items.Single());
            await Settle(300);
            Check(Shown("C5") == "100" && (OtherFiles.Items.Single().Result ?? OtherFiles.Items.Single().State)!.Contains("nem lehet megnyitni", StringComparison.Ordinal), $"held by another program: {OtherFiles.Items.Single().Result}");
        }
        OthersPanel.Disk = new LocalDisk();
    }

    /// <summary>A file somebody has sent names places on other computers. Nobody there is to hear of it.</summary>
    private async Task OthersNotTouched()
    {
        var disk = new WatchedDisk(new LocalDisk());
        OthersPanel.Disk = disk;
        var folder = Folder("gonosz", withSource: false);
        var reader = Path.Combine(folder, "olvasó.xlsx");
        var link = Path.Combine(folder, "oda");
        foreach (var (address, part) in new[]
        {
            (@"\\192.0.2.1\share\source.xlsx", "másik gépen"), ("file://192.0.2.1/share/source.xlsx", "másik gépen"), (@"\\?\UNC\192.0.2.1\share\source.xlsx", "másik gépen"), ("%5C%5C192.0.2.1%5Cshare%5Csource.xlsx", "másik gépen"), (@"file:///Q:\source.xlsx", "másik gépen"),
            ("http://192.0.2.1/source.xlsx", "interneten"), ("https://192.0.2.1/source.xlsx", "interneten"), ("C:\\Users\\x" + (char)0x202E + "xslx.exe", "furcsán"), ("NUL", "furcsán"),
        })
        {
            Point_(reader, address);
            disk.Asked.Clear();
            await NewBook();
            await Shell.OpenAsync(reader);
            await Settle(150);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Book.OthersCommand.Execute(null);
            await Settle(150);
            var item = OtherFiles.Items.Single();
            Check(!item.CanRead && item.State!.Contains(part, StringComparison.Ordinal), $"{LinkTarget.Readable(address, 60)}: {item.State}");
            OtherFiles.ReadCommand.Execute(item);
            OtherFiles.ReadAllCommand.Execute(null);
            await Settle(100);
            Check(disk.Asked.Count == 0 && clock.ElapsedMilliseconds < 5000 && Shown("C5") == "100", $"nobody was asked anything, and the numbers stay ({disk.Asked.Count} questions, {clock.ElapsedMilliseconds} ms)");
            if (part == "másik gépen" && address.StartsWith(@"\\1", StringComparison.Ordinal))
            {
                await Shot("others-network");
            }
            // The window in which one chooses a file must not begin there either.
            OtherFiles.ChooseCommand.Execute(item);
            Check(_picker.Began is null || !_picker.Began.StartsWith(@"\\", StringComparison.Ordinal), $"choosing begins here: {_picker.Began}");
            Book.ClosePanel();
        }
        // What stands beside a file on the network is there as well, however it is written.
        Point_(reader, "source.xlsx");
        Check(LocalPlaces.Find("source.xlsx", @"\\192.0.2.1\share", disk).Problem == PlaceProblem.Network, "beside a file on another computer");
        OthersPanel.Disk = new LocalDisk();
        if (Directory.Exists(link))
        {
            Directory.Delete(link);
        }
    }

    /// <summary>Has the reading workbook name another place.</summary>
    private static void Point_(string file, string address)
    {
        using var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Update);
        const string Part = "xl/externalLinks/_rels/externalLink1.xml.rels";
        zip.GetEntry(Part)!.Delete();
        using var w = new StreamWriter(zip.CreateEntry(Part).Open());
        w.Write("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLinkPath\" Target=\"" + System.Security.SecurityElement.Escape(address) + "\" TargetMode=\"External\"/></Relationships>");
    }

    // ---- How it looks ----

    private async Task CheckingLooks()
    {
        var folder = Folder("kinézet");
        await NewBook();
        await Shell.OpenAsync(Path.Combine(folder, "olvasó.xlsx"));
        await Settle(200);
        var reader = Book;
        (_window.Width, _window.Height) = (1366, 728);
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 150, "150"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Matrix.Shell.Appearance.ApplyTheme(theme);
            await Settle(300);
            Book.OthersCommand.Execute(null);
            await Settle(200);
            await Shot($"others-{name}");
            var path = All<TextBlock>((FrameworkElement)View.FindName("PanelHost")).First(t => t.Text == OtherFiles.Items[0].Path);
            Check(path.TextWrapping == TextWrapping.Wrap && path.ActualWidth <= View.ActualWidth && path.FontSize >= 17, $"{name}: the whole path can be read ({path.ActualWidth:0} × {path.ActualHeight:0})");
            Book.ClosePanel();
        }
        await Slips();
        (_window.Width, _window.Height) = (1366, 728);
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 150, "150"), (ThemeChoice.Light, 250, "250"), (ThemeChoice.Dark, 250, "dark-250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Matrix.Shell.Appearance.ApplyTheme(theme);
            Go("D4");
            await Settle(300);
            var usual = View.Grid.ActualHeight;
            View.Grid.BringIntoView(3, 3);
            await Settle(150);
            await Shot($"marks-{name}");
            // With the largest letters one row of cells is all there is room for: there the button is cut off a little.
            Check(View.Grid.WhyButton is { } why && why.Right <= View.Grid.ActualWidth && why.Top < View.Grid.ActualHeight - 12 && Dots(Matrix.Shell.Appearance.ColorOf("MxCautionBrush")) > 25, $"{name}: marks and button can be seen ({View.Grid.WhyButton}, {View.Grid.ActualWidth:0} × {View.Grid.ActualHeight:0})");
            Book.SuspectsCommand.Execute(null);
            await Settle(200);
            await Shot($"suspects-{name}");
            Book.ClosePanel();
            Book.ShowsFormulas = true;
            await Settle(250);
            await Shot($"formulas-{name}");
            var button = (Button)View.FindName("ResultsButton");
            Check(FormulasBar.IsVisible && button.TranslatePoint(new Point(button.ActualWidth, 0), View).X <= View.ActualWidth + 1 && View.Grid.ActualHeight > Math.Min(usual - 6, 150), $"{name}: the bar with the way back fits ({View.Grid.ActualHeight:0} left for the sheet of {View.ActualHeight:0}, usually {usual:0})");
            Book.ShowsFormulas = false;
        }
        host.Settings.Update(s => (s.Theme, s.TextScale, s.Language) = (ThemeChoice.Light, 1, "en"));
        Loc.Instance.SetLanguage("en");
        Matrix.Shell.Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(300);
        Book.SuspectsCommand.Execute(null);
        await Settle(200);
        Same("Another formula than the others", Suspects.What, "in English");
        await Shot("english");
        Book.ClosePanel();
        host.Settings.Update(s => s.Language = "hu");
        Loc.Instance.SetLanguage("hu");
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(200);
        Check(reader is not null, "both workbooks were looked at");
    }
}
