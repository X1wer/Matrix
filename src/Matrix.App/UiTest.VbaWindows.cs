// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.UI.Writing;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Forms;

namespace Matrix.App;

/// <summary>Windows of macros of Excel at work: typed into, pressed, closed, with the mouse and without.</summary>
internal sealed partial class UiTest
{
    private async Task ExcelWindows()
    {
        // What a key does has to be seen at once in these tests, however busy the computer is; but one of them is about slow macros.
        FormStage.Patience = TimeSpan.FromSeconds(5);
        await Part("customers are entered", CustomersAreEntered);
        await Part("every kind of control", EveryKindOfControl);
        await Part("a window beside a macro at work", AWindowBesideAMacro);
        await Part("a window goes wrong", AWindowGoesWrong);
        await Part("somebody types faster than a macro works", SomebodyTypesQuickly);
        await Part("details of windows", DetailsOfWindows);
        await Part("looks of windows at work", WindowsAtWork);
    }

    private FormStage Stage => (FormStage)Shell.Cover!;

    private LiveControl OnWindow(string name) => Stage.Shown!.Form.Find(name)!;

    private T On<T>(string name)
        where T : FrameworkElement => Stage.Shown!.Of(OnWindow(name))!.Keys as T ?? throw new InvalidOperationException(name + " is a " + Stage.Shown!.Of(OnWindow(name))!.Keys.GetType().Name);

    private bool KeyOnStage(Key key, ModifierKeys mods = ModifierKeys.None) => Stage.Press(key, mods);

    /// <summary>Letters come in one by one, as from the keyboard: what the macro does with one is done before the next.</summary>
    private void TypeOnStage(string letters)
    {
        foreach (var letter in letters)
        {
            TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, (IInputElement)Focused!, letter.ToString()));
        }
    }

    private string FocusOnStage => Stage.Shown?.Form.Focus?.Name ?? "-";

    /// <param name="macro">Its name.</param>
    /// <param name="asks">It has not been agreed to yet.</param>
    /// <param name="rests">It waits for the user; one that goes on working leaves no moment in which nothing is to be done.</param>
    private async Task Runs(string macro, bool asks = true, bool rests = true)
    {
        var module = VbaProject.Of(Book.Book)!.Modules.First(m => m.Name == "Modul1");
        var run = Book.RunVbaAsync(module, module.Procedures.First(p => p.Name == macro));
        _ = run.ContinueWith(t => _window.Dispatcher.BeginInvoke(() => Check(false, macro + " has ended with an error of the program: " + t.Exception)), TaskContinuationOptions.OnlyOnFaulted);
        if (asks)
        {
            await Asked(Loc.Get("Macro_AskTitle"), macro + " is asked about");
            Check(Shell.Dialog!.Text.Contains(Loc.Get("VbaForm_Ask"), StringComparison.Ordinal), "with a word about its window");
            Shell.Dialog.Choices[0].Command.Execute(null);
        }
        await Until(() => Shell.IsCovered && Stage.Shown is { ActualWidth: > 0 }, "its window is open");
        if (rests)
        {
            await Settle(150);
        }
    }

    private async Task CustomersAreEntered()
    {
        await OpenVba("vba-windows.xlsm");
        Fill("A1", ["Név", "Város", "Fizetés", "Kedvezmény"]);
        View.FocusSheet();
        await Runs("VevoFelvetele");
        Same("Új vásárló felvétele", Stage.Title, "with the words its author has given it");
        Same("txtNev", FocusOnStage, "the keyboard is at the first field");
        Check(Focused == On<TextBox>("txtNev"), $"also for Windows: {Focused}");
        Check(!Shell.UndoCommand.CanExecute(null) && !Shell.SaveCommand.CanExecute(null) && !Shell.MenuCommand.CanExecute(null), "nothing behind it can be used");
        Same("Név", System.Windows.Automation.AutomationProperties.GetName(On<TextBox>("txtNev")), "a field is called what stands beside it");
        await Shot("window-open");
        Usable("a window of a macro");
        Whole(Stage, "a window of a macro");

        // Everything with the keys.
        TypeOnStage("Kovács Ő");
        Same("Kovács Ő", OnWindow("txtNev").Text, "what is typed is known to the macro");
        Check(KeyOnStage(Key.Tab) && FocusOnStage == "cboVaros" && Focused == On<TextBox>("cboVaros"), "Tab leads on: " + FocusOnStage);
        TypeOnStage("p");
        Same("Pécs|1", On<TextBox>("cboVaros").Text + "|" + OnWindow("cboVaros").Row, "a town is found by its first letter");
        KeyOnStage(Key.F4);
        await Settle();
        Check(Stage.HasDrop && Stage.DropList.Items.Count == 5 && Stage.DropList.SelectedIndex == 1, "F4 opens the list");
        await Shot("window-list");
        KeyOnStage(Key.Down);
        KeyOnStage(Key.Down);
        Check(OnWindow("cboVaros").Text == "Pécs", "nothing is chosen on the way");
        KeyOnStage(Key.Enter);
        Check(!Stage.HasDrop && On<TextBox>("cboVaros").Text == "Miskolctapolca" && FocusOnStage == "cboVaros", "Enter does: " + On<TextBox>("cboVaros").Text);
        KeyOnStage(Key.Tab);
        Same("optKp", FocusOnStage, "into the frame");
        KeyOnStage(Key.Down);
        Check(FocusOnStage == "optKartya" && On<RadioButton>("optKartya").IsChecked == true && On<RadioButton>("optKp").IsChecked == false, "an arrow chooses the other one: " + FocusOnStage);
        KeyOnStage(Key.Enter);
        await Until(() => Shown("A2") == "Kovács Ő", "Enter saves: " + Shown("A2"));
        Same("Miskolctapolca|kártya|10", Shown("B2") + "|" + Shown("C2") + "|" + Shown("D2"), "all that was chosen is in the cells, and seen behind the window");
        Check(!Shown("E2").Contains('#'), "a long number has made room for itself: " + Shown("E2"));
        Check(FocusOnStage == "txtNev" && Focused == On<TextBox>("txtNev") && On<TextBox>("txtNev").Text == "", "and the window waits for the next one");

        // With the mouse; and what the macro has against it.
        TypeOnStage("R2D2");
        On<TextBox>("cboVaros").Focus();
        await Asked(Loc.F("Vba_From", "VevoFelvetele"), "the macro does not like the name");
        Check(Shell.Dialog!.Text.Contains("nem lehet szám", StringComparison.Ordinal), Shell.Dialog.Text);
        await Shot("window-question");
        await Answer(-1);
        await Until(() => !Shell.HasDialog && Focused == On<TextBox>("txtNev"), $"the keyboard has to stay: {FocusOnStage}, {Focused}");
        On<TextBox>("txtNev").Text = "Nagy Éva";
        On<TextBox>("cboVaros").Focus();
        await Settle();
        Same("cboVaros", FocusOnStage, "now it may go");
        PressButton(On<Button>("cmdMentes"));
        await Until(() => Shown("A3") == "Nagy Éva", "a press of the button is enough: " + Shown("A3"));
        PressButton(On<Button>("cmdMentes"));
        await Asked(Loc.F("Vba_From", "VevoFelvetele"), "without a name it asks for one");
        await Answer(-1);
        await Until(() => !Shell.HasDialog && FocusOnStage == "txtNev", "and leads to it");

        // The other page, the bar on it, a line pressed twice.
        var tabs = (TabControl)Stage.Shown!.Of(OnWindow("lapok"))!.Element;
        tabs.SelectedIndex = 1;
        await Settle();
        Check(OnWindow("lapok").Number == 1 && On<ScrollBar>("scrSzazalek").IsVisible, "the second page is in front");
        On<ScrollBar>("scrSzazalek").Focus();
        KeyOnStage(Key.PageDown);
        KeyOnStage(Key.Right);
        Check(OnWindow("cimSzazalek").Look.Caption == "Százalék: " + OnWindow("scrSzazalek").Number && OnWindow("scrSzazalek").Number > 10, "the bar tells its number: " + OnWindow("cimSzazalek").Look.Caption);
        await Shot("window-second-page");
        tabs.SelectedIndex = 0;
        On<ListBox>("lstCsoport").Focus();
        On<ListBox>("lstCsoport").SelectedIndex = 1;
        Check(OnWindow("lstCsoport").Row == 1, "a line is chosen");

        // Closed at the corner: the macro may ask.
        On<TextBox>("txtNev").Text = "félbehagyott";
        _window.Close();
        await Asked(Loc.F("Vba_From", "VevoFelvetele"), "closing the program closes the window first, and the macro asks");
        await Answer(1);
        await Settle(150);
        Check(Shell.IsCovered && _window.IsVisible && On<TextBox>("txtNev").Text == "félbehagyott", "no: everything is as it was");
        KeyOnStage(Key.Escape);
        await Until(() => !Shell.IsCovered && IsFree, "Esc presses the button that closes it");
        await Settle(150);
        Check(Shell.Toast!.StartsWith("„VevoFelvetele” lefutott.", StringComparison.Ordinal), "the macro is over: " + Shell.Toast);
        Check(Focused is Matrix.Sheets.UI.Grid.SheetGrid, $"and the keyboard is back at the sheet: {Focused} {(Focused as FrameworkElement)?.Name}");
        Same("Nagy Éva|", Shown("A3") + "|" + Shown("A4"), "what was not saved is not there");
        Shell.UndoCommand.Execute(null);
        Same("Kovács Ő|", Shown("A2") + "|" + Shown("A3"), "each customer is a step of its own");
        Shell.UndoCommand.Execute(null);
        Same("|Név", Shown("A2") + "|" + Shown("A1"), "one after the other");
        Shell.RedoCommand.Execute(null);
        Same("Kovács Ő", Shown("A2"), "and back again");
    }

    private async Task EveryKindOfControl()
    {
        await OpenVba("vba-windows.xlsm");
        await Runs("MindenFele");
        await Shot("window-all");
        Usable("a window with everything on it");
        Speaks(Stage, "everything on it");
        On<CheckBox>("jelol").Focus();
        ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(On<CheckBox>("jelol")).GetPattern(PatternInterface.Toggle)).Toggle();
        On<CheckBox>("jelol").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Settle();
        Check(OnWindow("jelol").IsOn == true && On<CheckBox>("jelol").IsChecked == true, "a box is ticked");
        KeyOnStage(Key.J, ModifierKeys.Alt);
        Check(OnWindow("jelol").IsOn == false, "Alt and its letter take that back");
        KeyOnStage(Key.J, ModifierKeys.Alt);
        On<ToggleButton>("nyomva").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(OnWindow("nyomva").IsOn == true && On<ToggleButton>("nyomva").IsChecked == true, "a button stays down");

        // A box that only takes what is in its list.
        var choice = On<FormChoice>("valaszt");
        choice.Focus();
        var spoken = UIElementAutomationPeer.CreatePeerForElement(choice);
        Check(spoken.GetAutomationControlType() == AutomationControlType.ComboBox && ((IValueProvider)spoken.GetPattern(PatternInterface.Value)).Value == "választék 3", "it says what is chosen");
        ((IExpandCollapseProvider)spoken.GetPattern(PatternInterface.ExpandCollapse)).Expand();
        await Settle();
        Check(Stage.HasDrop && Stage.DropList.Items.Count == 40, "its list opens");
        KeyOnStage(Key.End);
        KeyOnStage(Key.Enter);
        Same("választék 40", OnWindow("valaszt").Text, "the last one is chosen");
        TypeOnStage("v");
        Same("választék 1", OnWindow("valaszt").Text, "a letter leads to the next line with it");
        KeyOnStage(Key.Down);
        Same("választék 2", OnWindow("valaszt").Text, "and an arrow to the one below");

        On<TextBox>("beir").Focus();
        TypeOnStage("ban");
        Same("banán|3+2", On<TextBox>("beir").Text + "|" + On<TextBox>("beir").SelectionStart + "+" + On<TextBox>("beir").SelectionLength, "a word is made whole, and what was added is marked");
        On<TextBox>("csakszam").Focus();
        TypeOnStage("1x2k-3");
        Same("1203", On<TextBox>("csakszam").Text, "a field that only takes numbers");
        Check(!On<TextBox>("csakszam").IsReadOnly, "can be typed into");

        On<ScrollBar>("csuszka").Focus();
        KeyOnStage(Key.End);
        On<FormSpin>("szam").Focus();
        KeyOnStage(Key.Up);
        KeyOnStage(Key.Up);
        Same("Szám: 7", OnWindow("felirat").Look.Caption, "arrows count");
        ((IRangeValueProvider)UIElementAutomationPeer.CreatePeerForElement(On<FormSpin>("szam")).GetPattern(PatternInterface.RangeValue)).SetValue(9);
        await Settle();
        Same("Szám: 9", OnWindow("felirat").Look.Caption, "a screen reader can do that, too");
        On<PasswordBox>("titok").Focus();
        On<PasswordBox>("titok").Password = "Titok";
        Same("Titok", OnWindow("titok").Text, "a field that does not show what is typed");

        var list = On<ListBox>("tobb");
        list.Focus();
        list.SelectedItems.Add(list.Items[1]);
        list.SelectedItems.Add(list.Items[3]);
        Check(OnWindow("tobb").IsChosen(1) && OnWindow("tobb").IsChosen(3) && !OnWindow("tobb").IsChosen(2), "several lines are chosen");
        On<ListBox>("lista").Focus();
        On<ListBox>("lista").SelectedIndex = 5;
        await Shot("window-all-used");

        // Words with a macro behind them: in Excel only for the mouse.
        KeyOnStage(Key.Tab);
        for (var i = 0; i < 30 && Focused is not FormWords; i++)
        {
            KeyOnStage(Key.Tab);
        }
        Check(Focused is FormWords, $"Tab comes to them, too: {Focused}");
        KeyOnStage(Key.Enter);
        Same("Rákattintottál", OnWindow("kattint").Look.Caption, "and Enter presses them");
        // One that sends the keyboard on.
        On<TextBox>("tiltott").Focus();
        await Settle();
        Check(FocusOnStage == "kesz" && Focused == On<Button>("kesz"), $"a macro sends the keyboard on: {FocusOnStage}, {Focused}");
        KeyOnStage(Key.K, ModifierKeys.Alt);
        await Asked(Loc.F("Vba_From", "MindenFele"), "the button hides the window, and the macro goes on");
        Same("True|True|5|1,3,|választék 2|banán|1203|100|9|Titok", Shell.Dialog!.Text, "with everything that was done on it");
        await Answer(-1);
        await Until(() => IsFree && !Shell.IsCovered, "it is over");
        Check(Shell.Toast!.Contains("legközelebb újra üresen nyílik", StringComparison.Ordinal), "and says that the window will not remember: " + Shell.Toast);
    }

    private async Task AWindowBesideAMacro()
    {
        await OpenVba("vba-windows.xlsm");
        await Runs("Halado", rests: false);
        var first = OnWindow("hol").Look.Caption;
        await Until(() => OnWindow("hol").Look.Caption != first && ((TextBlock)((FormWords)Stage.Shown!.Of(OnWindow("hol"))!.Element).Content).Text.EndsWith("lépés", StringComparison.Ordinal), "the window shows how far the macro is");
        await Until(() => Stage.IsWorking, "and that it is at work");
        SavePng(Seen((FrameworkElement?)null), System.IO.Path.Combine(OutDir, "window-progress.png"));
        // The macro only looks now and then whether something was pressed: the press waits for that.
        PressButton(On<Button>("elég"));
        await Until(() => IsFree && !Shell.IsCovered, "a button on it ends it");
        Same("megszakítva", Shown("G1"), "in the way its author has thought of");
        Shell.UndoCommand.Execute(null);
        Same("", Shown("G1"), "undone");

        // And in the way that is always there.
        await Runs("Halado", asks: false, rests: false);
        await Until(() => Stage.IsWorking, "again at work");
        KeyOnStage(Key.Escape);
        await Until(() => IsFree && !Shell.IsCovered, "Esc stops it");
        Check(Shown("G1") == "" && Shell.Toast == Loc.Get("Macro_Stopped"), "nothing has stayed: " + Shell.Toast);
    }

    private async Task AWindowGoesWrong()
    {
        await OpenVba("vba-windows.xlsm");
        Fill("A1", ["fej"]);
        await Runs("Hosszu");
        TypeOnStage("jó");
        KeyOnStage(Key.Enter);
        Same("jó", Shown("A2"), "one is entered");
        On<TextBox>("mit").Text = "rossz";
        KeyOnStage(Key.Enter);
        await Asked(Loc.Get("Macro_FailedTitle"), "an error ends the macro");
        Check(Shell.Dialog!.Text.Contains(Loc.F("VbaForm_FailedText", "").Trim(), StringComparison.Ordinal) && !Shell.IsCovered, "and says what has stayed: " + Shell.Dialog.Text);
        await Answer(-1);
        await Settle();
        Same("fej|jó|", Shown("A1") + "|" + Shown("A2") + "|" + Shown("A3"), "what was done before is there, of the last step nothing");

        // One that never ends.
        FormStage.Patience = TimeSpan.FromMilliseconds(120);
        await Runs("Hosszu", asks: false);
        On<TextBox>("mit").Text = "sok";
        KeyOnStage(Key.Enter);
        await Until(() => Stage.IsWorking, "it does not come to an end");
        Check(KeyOnStage(Key.Tab) && FocusOnStage == "mit" | FocusOnStage == "ment", "nothing can be done on it meanwhile");
        KeyOnStage(Key.F6);
        await Task.Delay(300);
        Check(ReferenceEquals(Focused, Stage.StopButton) && !KeyOnStage(Key.Enter), $"but F6 leads to the button that stops it: {Focused}");
        PressButton(Stage.StopButton);
        await Until(() => IsFree && !Shell.IsCovered, "the button stops it");
        Same("jó|", Shown("A2") + "|" + Shown("A3"), "and takes back what was not finished");
        FormStage.Patience = TimeSpan.FromSeconds(5);

        // Stopped while it only waits; something had been entered before.
        await Runs("Hosszu", asks: false);
        On<TextBox>("mit").Text = "másik";
        KeyOnStage(Key.Enter);
        KeyOnStage(Key.F6);
        Check(ReferenceEquals(Focused, Stage.StopButton), $"F6 leads to the button around it: {Focused}");
        KeyOnStage(Key.F6);
        Check(Focused == On<TextBox>("mit") || Focused == On<Button>("ment"), $"and back: {Focused}");
        PressButton(Stage.StopButton);
        await Until(() => IsFree && !Shell.IsCovered, "stopped");
        Check(Shown("A3") == "másik" && Shell.Toast == Loc.Get("VbaForm_Stopped"), "what was entered is there: " + Shell.Toast);
    }

    /// <summary>Behind every letter this macro works for a quarter of a second: nothing of what is typed meanwhile gets lost, or comes in another order.</summary>
    private async Task SomebodyTypesQuickly()
    {
        FormStage.Patience = TimeSpan.FromMilliseconds(40);
        await OpenVba("vba-windows.xlsm");
        Fill("A1", ["fej"]);
        await Runs("Hosszu", asks: false);
        TypeOnStage("lasx");
        Check(!Stage.IsFree && OnWindow("mit").Text.Length < 4, "the macro is behind: " + OnWindow("mit").Text);
        Check(KeyOnStage(Key.Back), "a key waits as well");
        TypeOnStage("san");
        KeyOnStage(Key.Space);
        TypeOnStage("jó");
        KeyOnStage(Key.Enter);
        KeyOnStage(Key.Enter);
        await Until(() => Stage.IsFree, "it has caught up");
        Same("lassan jó", OnWindow("mit").Text, "everything has come, in its order");
        Same("lassan jó|", Shown("A2") + "|" + Shown("A3"), "Enter was pressed twice while it was at work: that counts once");

        // After a press of the mouse, which does not count while the macro is at work, the letters were meant for another place.
        KeyOnStage(Key.Tab);
        await Until(() => Stage.IsFree && FocusOnStage == "mit", "back in the box: " + FocusOnStage);
        TypeOnStage("la");
        On<Button>("ment").RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        TypeOnStage("x");
        await Until(() => Stage.IsFree, "caught up again");
        Same("la", OnWindow("mit").Text, "nothing comes to the wrong place");
        TypeOnStage("b");
        await Until(() => Stage.IsFree && OnWindow("mit").Text == "lab", "and then it goes on: " + OnWindow("mit").Text);
        KeyOnStage(Key.Escape);
        await Until(() => Stage.IsFree, "Esc");
        PressButton(Stage.StopButton);
        await Until(() => IsFree && !Shell.IsCovered, "stopped");
        FormStage.Patience = TimeSpan.FromSeconds(5);
    }

    /// <summary>Found by reading the code before a release: what a macro decides late, what it changes, and windows without anything to write into.</summary>
    private async Task DetailsOfWindows()
    {
        FormStage.Patience = TimeSpan.FromMilliseconds(40);
        await OpenVba("vba-windows.xlsm");
        await Runs("Reszletek");
        Same("jegy", FocusOnStage, "at the first box");
        TypeOnStage("1kx2");
        Check(KeyOnStage(Key.Back), "a key behind them");
        TypeOnStage("3");
        await Until(() => Stage.IsFree, "the macro has decided about all of them");
        Same("103", OnWindow("jegy").Text, "what it changes is changed, what it does not want is gone, and nothing else, although it takes its time");
        KeyOnStage(Key.Tab);
        await Until(() => Stage.IsFree && FocusOnStage == "gomb", "the next box: " + FocusOnStage);
        // A key, and then the letter it stands for, as Windows sends them.
        foreach (var letter in "aqb")
        {
            Check(!KeyOnStage(KeyInterop.KeyFromVirtualKey(char.ToUpperInvariant(letter))), "a letter comes by itself");
            TypeOnStage(letter.ToString());
        }
        KeyOnStage(Key.Tab);
        await Until(() => Stage.IsFree, "decided");
        Same("ab|nagy", OnWindow("gomb").Text + "|" + FocusOnStage, "a key that was refused brings no letter, and Tab goes on");
        FormStage.Patience = TimeSpan.FromSeconds(5);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Stage.Act(r => r.Press(OnWindow("mind")));
        await Settle();
        Check(On<ListBox>("nagy").SelectedItems.Count == 5000 && clock.ElapsedMilliseconds < 4000, $"5000 lines chosen by the macro: {On<ListBox>("nagy").SelectedItems.Count}, {clock.ElapsedMilliseconds} ms");

        byte[] Colour()
        {
            // Taken from the picture of the whole window: it is what is seen that counts.
            var element = Stage.Shown!.Of(OnWindow("kep"))!.Element;
            var all = Seen((FrameworkElement?)null);
            var root = (FrameworkElement)_window.Content;
            var at = element.TransformToAncestor(root).Transform(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
            var dot = new byte[4];
            all.CopyPixels(new Int32Rect((int)(at.X / root.ActualWidth * all.PixelWidth), (int)(at.Y / root.ActualHeight * all.PixelHeight), 1, 1), dot, 4, 0);
            return dot;
        }
        await Shot("window-details");
        var red = Colour();
        Stage.Act(r => r.Press(OnWindow("csere")));
        await Settle();
        var blue = Colour();
        Check(red[2] > 200 && red[0] < 60 && blue[0] > 200 && blue[2] < 60, $"another picture in the same place is seen: {red[2]},{red[0]} then {blue[2]},{blue[0]}");

        Stage.Act(r => r.Press(OnWindow("lapoz")));
        await Settle();
        Check(Stage.HasDrop && Stage.DropList.Items.Count == 2 && Stage.Failed is null, "a list on a page that has just come to the front opens");
        KeyOnStage(Key.Escape);

        var words = Stage.Shown!.Of(OnWindow("szines"))!.Element;
        words.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseMoveEvent });
        Same("s", OnWindow("szines").Look.Tag, "the mouse over something is not over the window as well");
        PressButton(Stage.StopButton);
        await Until(() => IsFree && !Shell.IsCovered, "stopped");

        // Nothing on it takes the keyboard.
        await Runs("CsakSzoveg");
        var close = Stage.Tools[2];
        Check(ReferenceEquals(Focused, close), $"the keyboard is at the button that closes it: {Focused}");
        Check(!KeyOnStage(Key.Enter) && !KeyOnStage(Key.Tab) && !KeyOnStage(Key.Left), "the keys do there what they always do");
        Same("13 9 37 ", OnWindow("szoveg").Look.Caption, "and the macro hears of them");
        KeyOnStage(Key.F6);
        Check(ReferenceEquals(Focused, Stage.StopButton), $"F6 leads to the button that stops it: {Focused}");
        KeyOnStage(Key.F6);
        Check(ReferenceEquals(Focused, close), $"and back: {Focused}");
        await Shot("window-only-words");
        PressButton(close);
        await Until(() => IsFree && !Shell.IsCovered, "closed");
    }

    private async Task WindowsAtWork()
    {
        await OpenVba("vba-windows.xlsm");
        foreach (var (theme, percent, width) in new[] { (ThemeChoice.Light, 250, 1380), (ThemeChoice.Dark, 100, 1380), (ThemeChoice.Neon, 175, 1380), (ThemeChoice.Light, 100, 900) })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            _window.Width = width;
            var name = $"{theme}-{percent}-{width}".ToLowerInvariant();
            await Settle(250);
            foreach (var macro in new[] { "VevoFelvetele", "MindenFele" })
            {
                await Runs(macro, asks: false);
                Check(Stage.StopButton.IsVisible && Stage.Shown!.ActualWidth > 100, $"{macro}, {name}: {Stage.Shown!.ActualWidth * Stage.Scale:0} units wide, {Stage.Scale:0.00} times as large");
                await Shot($"window-{macro.ToLowerInvariant()}-{name}");
                Whole(Stage, macro + ", " + name);
                Usable(macro + ", " + name);
                if (macro == "VevoFelvetele")
                {
                    On<TextBox>("cboVaros").Focus();
                    KeyOnStage(Key.F4);
                    await Shot($"window-list-{name}");
                    KeyOnStage(Key.Escape);
                    KeyOnStage(Key.Escape);
                }
                else
                {
                    PressButton(Stage.StopButton);
                }
                await Until(() => IsFree && !Shell.IsCovered, "closed");
            }
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        _window.Width = 1380;
        await Settle(200);
    }
}
