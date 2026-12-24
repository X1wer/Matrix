// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Common.Ooxml;
using Matrix.Common.Settings;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Writing;
using Matrix.Sheets.Vba;

namespace Matrix.App;

/// <summary>Looking at the macros of Excel in a file: nothing of them runs, whatever is pressed.</summary>
internal sealed partial class UiTest
{
    private async Task ExcelMacros()
    {
        await Part("honest ones", CalmMacros);
        await Part("suspicious ones", AlarmingMacros);
        await Part("they stay as they are", MacrosAreKept);
        await Part("damaged, hollow and none", OtherMacros);
    }

    private VbaPage Reading => (VbaPage)Shell.Page;

    private TextBox VbaText => Reading.Editor.Box;

    private async Task<string> OpenVba(string name)
    {
        var path = Path.Combine(OutDir, name);
        File.Copy(Path.Combine(host.Paths.DataDir, name), path, true);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(300);
        Same(path, Shell.FilePath, name + " is open");
        return path;
    }

    private async Task Choose(string name)
    {
        Reading.List.SelectedItem = Reading.List.Items.Cast<VbaItem>().First(i => i.Name == name);
        await Settle();
    }

    private async Task Seek(string text, string expected)
    {
        Reading.SearchField.Text = text;
        await Until(() => Reading.Counted == expected, $"“{text}”: {expected}, {Reading.Counted}");
        await Settle(40);
    }

    /// <summary>A button that is pressed this way does its work a moment later.</summary>
    private async Task PressCopy()
    {
        PressButton(Reading.CopyButton);
        await Settle(20);
    }

    private string LineOf(int start) => VbaText.Text[..start].Count(c => c == '\n').ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task CalmMacros()
    {
        await OpenVba("vba-calm.xlsm");
        Check(View.NoticeBar.IsVisible && View.VbaButton.IsVisible && !Book.IsAlarm && Book.Notice!.Contains("makrók", StringComparison.Ordinal), "the notice offers to look at them: " + Book.Notice);
        await Shot("vba-calm-notice");
        PressButton(View.VbaButton);
        await Settle(200);
        Check(Shell.Page is VbaPage && Reading.Shown is null && Reading.Overview.IsVisible, "the overview comes first");
        await Shot("vba-calm");
        Usable("the page about the macros of Excel");
        Same("Nem láttam bennük gyanúsat", Reading.Said[0], "the verdict");
        Check(!Reading.Said.Any(s => s.StartsWith('!')) && Reading.Said.Contains("Magától indul, amikor a fájl megnyílik: Workbook_Open (ThisWorkbook)") && Reading.Said.Any(s => s.StartsWith("Gomb vagy kép indítja a „Költségek” lapon: HaviÖsszesítő", StringComparison.Ordinal)), "how they are started is said: " + string.Join(" | ", Reading.Said));
        Same("Áttekintés,ThisWorkbook,Workbook_Open,Összesítés,HaviÖsszesítő,Színez,Határ", string.Join(',', Reading.List.Items.Cast<VbaItem>().Select(i => i.Name)), "the list, without the empty module of the sheet");
        Same("Billentyű indítja: Ctrl+Shift+S", Reading.List.Items.Cast<VbaItem>().First(i => i.Name == "Színez").About, "with the key of a macro");

        await Choose("Színez");
        Check(Reading.Editor.IsVisible && !Reading.Overview.IsVisible && VbaText.Text.Contains("Összeadja a hónap költségeit", StringComparison.Ordinal), "a macro is chosen: its text is seen");
        Same("14", LineOf(VbaText.SelectionStart), "at its beginning");
        await Shot("vba-calm-text");
        Usable("the text of a macro");
        var worst = Enumerable.Range(0, 40).Max(n => Math.Abs(Reading.Editor.LeftOf(9, n) - Reading.Editor.LeftOf(9, 0) - Reading.Editor.DrawnWidth(VbaText.GetLineText(9)[..n])));
        Check(worst < 0.6, $"the coloured letters are where the real ones are: {worst:0.00}");

        // It cannot be changed.
        var text = VbaText.Text;
        VbaText.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, VbaText, "x")) { RoutedEvent = TextCompositionManager.TextInputEvent });
        Check(!ApplicationCommands.Cut.CanExecute(null, VbaText) && !ApplicationCommands.Paste.CanExecute(null, VbaText), "neither cutting nor pasting is offered");
        Press(VbaText, Key.Delete);
        Press(VbaText, Key.Enter);
        Check(VbaText.IsReadOnly && VbaText.Text == text && !Book.Book.History.IsDirty, "nothing can be written into it");

        // Copying.
        var clipboard = (Matrix.Shell.TestClipboard)host.Clipboard;
        await PressCopy();
        Check(clipboard.GetText() is { } copied && copied.StartsWith("Sub Színez()\r\n", StringComparison.Ordinal) && copied.EndsWith("\r\nEnd Sub", StringComparison.Ordinal), "the macro that is chosen is copied: " + clipboard.GetText());
        Same("A „Színez” makró szövege a vágólapon van.", Shell.Toast, "and that is said");
        VbaText.Select(0, 15);
        ApplicationCommands.Copy.Execute(null, VbaText);
        Same("Option Explicit", clipboard.GetText(), "what is marked is copied");
        await Choose("Összesítés");
        await PressCopy();
        Same(text.Replace("\n", "\r\n"), clipboard.GetText(), "the whole module is copied, every letter of it");
        clipboard.IsHeld = true;
        await PressCopy();
        Same(Loc.Get("Vba_CopyFailed"), Shell.Toast, "another program holds the clipboard");
        clipboard.IsHeld = false;

        // Searching goes through all of them.
        Check(Reading.Press(Key.F, ModifierKeys.Control), "Ctrl+F");
        await Seek("havi", "2 / 3");
        Check(Reading.Shown?.Name == "Összesítés" && VbaText.SelectedText == "Havi" && LineOf(VbaText.SelectionStart) == "4", "from the text that is seen: " + VbaText.SelectedText);
        await Shot("vba-search");
        Check(!VbaText.IsKeyboardFocused && Reading.Editor.FoundAt is { IsEmpty: false, Width: > 30 }, "and it is marked, though the keyboard is still in the search field: " + Reading.Editor.FoundAt);
        Reading.Press(Key.F3, ModifierKeys.None);
        Same("3 / 3 Havi", Reading.Counted + " " + VbaText.SelectedText, "the next one, capital or small");
        Reading.Press(Key.F3, ModifierKeys.None);
        Same("1 / 3 ThisWorkbook", Reading.Counted + " " + Reading.Shown?.Name, "it goes on in the other modules");
        Same("Workbook_Open", ((VbaItem)Reading.List.SelectedItem).Name, "and the list goes with it");
        Reading.Press(Key.F3, ModifierKeys.None);
        Same("2 / 3", Reading.Counted, "and so round and round");
        Reading.Press(Key.F3, ModifierKeys.Shift);
        Same("1 / 3", Reading.Counted, "backwards as well");
        await Seek("nincsilyen", "Nincs találat");
        Reading.Press(Key.F3, ModifierKeys.None);
        await Seek("", "");
        await Choose("Áttekintés");
        Check(Reading.Overview.IsVisible && !Reading.Editor.IsVisible, "back to the overview");
        await PressCopy();
        Check(clipboard.GetText()!.StartsWith("Nem láttam bennük gyanúsat\r\n", StringComparison.Ordinal), "the overview can be copied too");
        foreach (var open in All<ToggleButton>(Reading.OverviewList).ToList())
        {
            ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(open)).Toggle();
            open.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        await Settle();
        await Shot("vba-calm-open");
        PressButton(All<Button>(Reading.OverviewList).First(b => b.IsVisible));
        await Settle();
        Check(Reading.Editor.IsVisible && VbaText.SelectionLength > 0, "a place that is pressed is shown: " + VbaText.SelectedText);

        // The other language.
        Loc.Instance.SetLanguage("en");
        await Choose("Overview");
        await Settle();
        Same("I have seen nothing suspicious in them", Reading.Said[0], "in English");
        await Shot("vba-calm-english");
        Loc.Instance.SetLanguage("hu");
        await Settle();
        Shell.Back();
        await Settle();
        Check(Shell.IsDocumentShown && !Book.Book.History.IsDirty && Shown("F1") == "", "back on the sheet, and nothing has run");
        Book.CloseNoticeCommand.Execute(null);
        await Settle();
        Check(!View.NoticeBar.IsVisible && !Book.HasVbaNotice, "the notice can be closed");
        View.Ribbon.Show(5, remember: false);
        await Settle();
        await Shot("vba-ribbon");
        Book.VbaCommand.Execute(null);
        await Settle();
        Check(Shell.Page is VbaPage, "the button of the ribbon opens them as well");
        Shell.Back();
    }

    private async Task AlarmingMacros()
    {
        await OpenVba("vba-alarm.xlsm");
        Check(Book.IsAlarm && Book.Notice!.StartsWith(Loc.Get("Vba_NoticeAlarm"), StringComparison.Ordinal), "the notice warns: " + Book.Notice);
        await Shot("vba-alarm-notice");
        PressButton(View.VbaButton);
        await Settle(200);
        await Shot("vba-alarm");
        Usable("the page about suspicious macros");
        Same("Vigyázat: gyanús dolgokat is csinálnának", Reading.Said[0], "the verdict");
        Same("RunsProgram,Deletes,InPieces,StartsItself", string.Join(',', Book.Vba!.Reasons), "what is suspicious");
        Check(Reading.Said.Contains("  – Modul1, 6. sor: Shell \"notepad.exe\"") && Reading.Said.Contains(Loc.Get("Vba_Locked")) && Reading.Said.Any(s => s.Contains("Frobnicate", StringComparison.Ordinal)) && Reading.Said.Any(s => s.Contains("eszkozok.xlam", StringComparison.Ordinal)), "with its place, the lock, what is not known, and the other file: " + string.Join(" | ", Reading.Said));
        Reading.OverviewScroll.ScrollToEnd();
        await Shot("vba-alarm-end");
        PressButton(All<Button>(Reading.OverviewList).First(b => System.Windows.Automation.AutomationProperties.GetName(b).Contains("Shell", StringComparison.Ordinal)));
        await Settle();
        Same("    Shell \"notepad.exe\", vbNormalFocus", VbaText.SelectedText, "pressing a place marks its line");
        Same("Indul", ((VbaItem)Reading.List.SelectedItem).Name, "and the macro in the list");
        await Shot("vba-alarm-text");
        Check(Reading.List.Items.Cast<VbaItem>().Where(i => i.IsSuspicious).Select(i => i.Name).SequenceEqual(["ThisWorkbook", "Workbook_Open", "Modul1", "Indul", "Takarít"]), "the suspicious ones are marked in the list");
        Check(!Process.GetProcessesByName("notepad").Any(p => p.StartTime > Process.GetCurrentProcess().StartTime), "nothing was started");
        Shell.Back();
    }

    private async Task MacrosAreKept()
    {
        var path = await OpenVba("vba-calm.xlsm");
        byte[] Part(string file) => OoxmlPackage.Read(File.ReadAllBytes(file)).Bytes("xl/vbaProject.bin") ?? [];
        var before = Part(path);
        // With a panel open, a cut range waiting, and something to undo.
        Book.RecordingsCommand.Execute(null);
        await Settle();
        Check(Book.Panel is RecordingsPanel { HasVba: true }, "the panel of the recordings tells of them as well");
        await Shot("vba-panel");
        Usable("the panel with macros of Excel");
        Go("A2:C2");
        Book.CutCommand.Execute(null);
        Go("E9");
        Type("új");
        Book.VbaCommand.Execute(null);
        await Settle(200);
        Check(Shell.Page is VbaPage, "opened over an open panel");
        Check(!Shell.UndoCommand.CanExecute(null), "nothing can be undone that is not in sight");
        await Choose("Színez");
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved from the page");
        Check(before.AsSpan().SequenceEqual(Part(path)), "the macros are in the file byte for byte");
        Check(Shell.Page is VbaPage && Reading.Shown?.Name == "Összesítés", "the page stays as it was");
        Shell.Back();
        await Settle();
        Check(Book.Panel is RecordingsPanel && Shown("E9") == "új", "the panel is still there");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Shown("E9") == "" && Shown("A2") == "január", "undone");
        Book.ClosePanel();
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved again");
        Check(before.AsSpan().SequenceEqual(Part(path)), "and still the same");
        // The name of the sheet changes: the page says the new one.
        Book.Editor.RenameSheet(Sheet, "Kiadások");
        Book.VbaCommand.Execute(null);
        await Settle();
        Check(Reading.Said.Any(s => s.Contains("„Kiadások” lapon", StringComparison.Ordinal)), "the sheet of a button is called as it is now");
        Shell.Home();
        // Without macros.
        var plain = Path.Combine(OutDir, "vba-plain.xlsx");
        _picker.Answers.Enqueue(plain);
        Shell.SaveAsCommand.Execute(null);
        await Answer(1);
        await Until(() => IsFree && File.Exists(plain), "saved as a plain workbook");
        Check(Part(plain).Length == 0, "there are no macros in it");
        await NewBook();
        await Shell.OpenAsync(plain);
        await Settle(200);
        Check(!Book.HasVba && Book.Notice?.Contains("makrók", StringComparison.Ordinal) != true, "and none are spoken of");
    }

    private async Task OtherMacros()
    {
        await OpenVba("vba-broken.xlsm");
        Check(!Book.IsAlarm && View.VbaButton.IsVisible, "damaged macros do not keep the file from opening");
        Book.VbaCommand.Execute(null);
        await Settle(200);
        Check(Reading.Said[0] == "Nem tudom elolvasni a makrókat" && Reading.List.Items.Count == 1, "it says that they cannot be read");
        await Shot("vba-broken");
        Shell.Back();
        await OpenVba("vba-hollow.xlsm");
        Check(!Book.HasVba && Book.Notice is null, "nothing is said about macros when there is nothing in them: " + Book.Notice);
        Book.VbaCommand.Execute(null);
        Check(Shell.IsDocumentShown && Shell.Toast == Loc.Get("Vba_None"), "the button says that there are none");
        await NewBook();
        Book.VbaCommand.Execute(null);
        Check(Shell.IsDocumentShown && Shell.Toast == Loc.Get("Vba_None"), "nor in a new workbook");
        Book.RecordingsCommand.Execute(null);
        Check(Book.Panel is RecordingsPanel { HasVba: false }, "and the panel does not offer it");
        Book.ClosePanel();
    }

    /// <summary>With the other measurements of speed, where nothing of this test runs beside it.</summary>
    private async Task LongMacros()
    {
        await NewBook();
        var path = Path.Combine(OutDir, "vba-large.xlsm");
        File.Copy(Path.Combine(host.Paths.DataDir, "vba-large.xlsm"), path, true);
        var watch = Stopwatch.StartNew();
        await Shell.OpenAsync(path);
        Check(watch.ElapsedMilliseconds < 8000, $"a file with 65,000 lines of macros is opened: {watch.ElapsedMilliseconds} ms");
        await Settle(200);
        async Task Timed(string what, int limit, Func<Task> work)
        {
            watch.Restart();
            await work();
            await Settle(0);
            Check(watch.ElapsedMilliseconds < limit, $"{what}: {watch.ElapsedMilliseconds} ms");
        }
        await Timed("the page with 13,000 macros", 6000, async () =>
        {
            Book.VbaCommand.Execute(null);
            await Settle(0);
        });
        await Timed("the last macro of 65,000 lines", 6000, () => Choose("Makró12999"));
        Check(VbaText.GetRectFromCharacterIndex(VbaText.SelectionStart) is { IsEmpty: false } at && at.Y >= 0 && at.Y < VbaText.ViewportHeight, "it is in sight: " + VbaText.GetRectFromCharacterIndex(VbaText.SelectionStart));
        Same("64995", LineOf(VbaText.SelectionStart), "and the right one");
        await Shot("vba-long");
        await Timed("searching in it", 6000, () => Seek("A 12345.", "1 / 1"));
        Same("A 12345.", VbaText.SelectedText, "found");
        // The text field of Windows itself is a line wrong here.
        Same(LineOf(VbaText.SelectionStart), Reading.Editor.FoundLine.ToString(System.Globalization.CultureInfo.InvariantCulture), "and its line has the right number");
        Check(Math.Abs(Reading.Editor.FoundAt.Y - VbaText.GetRectFromCharacterIndex(VbaText.SelectionStart).Y) < 1, "and is marked where it is");
        await Shot("vba-long-found");
        await Seek("Makró", "1 / 10000+");
        await Timed("a line of 900,000 letters", 6000, () => Choose("Széles"));
        Check(VbaText.Text.Contains(Loc.Get("Vba_LineGoesOn"), StringComparison.Ordinal) && VbaText.Text.Length < 5000, "it is shown in part, and that is said");
        await PressCopy();
        Check(((Matrix.Shell.TestClipboard)host.Clipboard).GetText()!.Length > 900_000, "but copied whole");
        VbaText.SelectAll();
        await PressCopy();
        Check(((Matrix.Shell.TestClipboard)host.Clipboard).GetText()! is { Length: > 900_000 } all && !all.Contains(Loc.Get("Vba_LineGoesOn"), StringComparison.Ordinal), "also when it is marked");
        VbaText.Select(3, 10);
        await PressCopy();
        Same(VbaText.SelectedText.ReplaceLineEndings("\r\n"), ((Matrix.Shell.TestClipboard)host.Clipboard).GetText()!, "a part of it is copied as it is marked");
        Shell.Back();
    }

    private async Task VbaLooks()
    {
        await OpenVba("vba-alarm.xlsm");
        foreach (var (theme, percent) in new[] { (ThemeChoice.Light, 100), (ThemeChoice.Light, 250), (ThemeChoice.Dark, 100), (ThemeChoice.Dark, 250), (ThemeChoice.Neon, 100), (ThemeChoice.Neon, 175) })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            var name = $"{theme}-{percent}".ToLowerInvariant();
            await Settle(250);
            await Shot($"vba-bar-{name}");
            Whole(View.NoticeBar, "the notice, " + name);
            Check(View.VbaButton.IsVisible && View.Grid.ActualHeight > 45, $"the sheet has room below the notice, {name}: {View.Grid.ActualHeight:0}");
            Book.VbaCommand.Execute(null);
            await Settle(300);
            await Shot($"vba-page-{name}");
            Whole(Reading, "the overview, " + name);
            Check(Reading.Overview.IsVisible && Reading.Overview.ActualHeight > 90, $"the overview has room, {name}: {Reading.Overview.ActualHeight:0}");
            if (Reading.ListButton.IsVisible)
            {
                Check(!Reading.List.IsVisible, "the list waits behind its button, " + name);
                ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(Reading.ListButton)).Toggle();
                Reading.ListButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Settle();
                Check(Reading.List.IsVisible && Reading.List.ActualHeight > 90 && !Reading.Overview.IsVisible, $"the list has room, {name}: {Reading.List.ActualHeight:0}");
                await Shot($"vba-list-{name}");
                Whole(Reading, "the list, " + name);
            }
            await Choose("Indul");
            Check(Reading.Editor.IsVisible && Reading.Editor.ActualHeight > 90, $"the text has room, {name}: {Reading.Editor.ActualHeight:0}");
            await Seek("notepad", "1 / 1");
            Check(VbaText.SelectedText == "notepad" && VbaText.GetRectFromCharacterIndex(VbaText.SelectionStart) is var at && at.X > -1 && at.X < VbaText.ViewportWidth, "what was found is in sight, " + name);
            Check(!Reading.Editor.FoundAt.IsEmpty, "and marked, " + name);
            await Shot($"vba-text-{name}");
            Whole(Reading, "the text, " + name);
            Shell.Back();
            await Settle();
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
    }
}
