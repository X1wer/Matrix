// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Common.Settings;
using Matrix.Sheets.UI.Writing;
using Matrix.Sheets.Vba.Forms;

namespace Matrix.App;

/// <summary>Windows made by the author of macros of Excel: how they look, what is on them, the way to their macros; and macros with classes that run.</summary>
internal sealed partial class UiTest
{
    private async Task ExcelForms()
    {
        await Part("a window and its macros", AWindowOfMacros);
        await Part("pages, frames, pictures", OtherWindows);
        await Part("a macro with a class", MacrosWithClasses);
        await Part("looks of windows", WindowLooks);
        await Part("letters from elsewhere", LettersFromElsewhere);
    }

    private FormLook FormLook => Reading.Look!;

    private VbaControl OnForm(string name) => FormLook.Form.Window.All.First(c => c.Name == name);

    private async Task PressOnForm(string name)
    {
        var r = FormLook.Picture.PlaceOf(OnForm(name))!.Value;
        FormLook.Picture.Press(new Point(r.X + r.Width / 2, r.Y + r.Height / 2));
        await Settle();
    }

    /// <summary>Pressed the way a screen reader does it.</summary>
    private static void PressState(ToggleButton button) => ((System.Windows.Automation.Provider.IToggleProvider)System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(button)).Toggle();

    private string ChosenOnForm => (FormLook.List.SelectedItem as FormItem)?.Control.Name ?? "";

    private async Task AWindowOfMacros()
    {
        await OpenVba("vba-forms.xlsm");
        Book.VbaCommand.Execute(null);
        await Settle(200);
        Check(Reading.Said.Contains("Vevo: „Új vásárló felvétele”, 17 elem van rajta"), "the overview tells of the windows: " + string.Join(" | ", Reading.Said));
        await Shot("form-overview");
        PressButton(All<Button>(Reading.OverviewList).First(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Vevo:", StringComparison.Ordinal)));
        await Settle(200);
        Check(FormLook.IsVisible && FormLook.Picture.ActualWidth > 300 && FormLook.List.IsVisible, "pressed there, the window is seen");
        Check(Reading.Editor.IsVisible, "with its macros beside it, for there is room");
        await Shot("form-wide");
        Usable("the look of a window");
        Whole(Reading, "the look of a window");

        // Pressed on the picture, chosen in the list; and the other way round.
        await PressOnForm("cmdMentes");
        Same("cmdMentes", ChosenOnForm, "what is pressed on the picture is chosen in the list");
        Check(FormLook.Picture.Marked?.Name == "cmdMentes" && ((FormItem)FormLook.List.SelectedItem).ToString() == "Gomb: „Mentés”, cmdMentes; az Enter is ezt nyomja meg; Alt+M", "and told in words: " + FormLook.List.SelectedItem);
        await Shot("form-marked");
        Same("cmdMentes_Click", string.Join(',', All<Button>(FormLook.Ways).Select(b => ((TextBlock)b.Content).Text)), "the way to its macro");
        PressButton(All<Button>(FormLook.Ways).First());
        await Settle();
        Check(Reading.Editor.IsVisible && LineOf(VbaText.SelectionStart) == "4" && ((VbaItem)Reading.List.SelectedItem).Name == "cmdMentes_Click", "leads there: " + LineOf(VbaText.SelectionStart));
        FormLook.List.SelectedIndex = 0;
        await Settle();
        Check(FormLook.Picture.Marked is null && All<Button>(FormLook.Ways).Count() == 1, "the window itself has a macro as well, and is not marked");
        FormLook.List.SelectedItem = FormLook.List.Items.Cast<FormItem>().First(i => i.Control.Name == "optKartya");
        await Settle();
        Check(FormLook.Picture.Marked?.Name == "optKartya" && !All<Button>(FormLook.Ways).Any(), "what has no macro says so");

        // A page behind another one comes to the front, from the list and by its tab.
        Check(FormLook.Picture.PlaceOf(OnForm("scrSzazalek")) is null, "what stands on another page is not on the picture");
        FormLook.List.SelectedItem = FormLook.List.Items.Cast<FormItem>().First(i => i.Control.Name == "scrSzazalek");
        await Settle();
        Check(FormLook.Picture.PlaceOf(OnForm("scrSzazalek")) is { Width: > 50 } && FormLook.Picture.PlaceOf(OnForm("txtMegj")) is null, "chosen, its page is in front");
        await Shot("form-second-page");
        var tabs = FormLook.Picture.PlaceOf(OnForm("lapok"))!.Value;
        FormLook.Picture.Press(new Point(tabs.X + 12, tabs.Y + 8));
        await Settle();
        Check(ChosenOnForm == "Page1" && FormLook.Picture.PlaceOf(OnForm("txtMegj")) is not null, "its tab brings the first one back: " + ChosenOnForm);

        // Nothing on it does anything.
        Check(!Book.Book.History.IsDirty && !Shell.HasDialog, "nothing was started");
        await Choose("cmdMentes_Click");
        Check(Reading.RunSays == Loc.Get("Vba_OnlyUsed") || Reading.RunSays!.StartsWith(Loc.F("Vba_Barred", ""), StringComparison.Ordinal), "a macro of a window cannot be run by itself: " + Reading.RunSays);
        await Choose("VevoFelvetele");
        Same(Loc.Get("Vba_CanRun"), Reading.RunSays, "one that opens a window can be run");
        Check(Reading.Look is null && Reading.Editor.IsVisible, "an ordinary module has no look");

        // In a window that is not so wide one takes the place of the other.
        _window.Width = 1100;
        await Settle(200);
        await Choose("Vevo");
        Check(FormLook.IsVisible && !Reading.Editor.IsVisible && Reading.LookButton.IsVisible && Reading.LookButton.IsChecked == true, "in less room the look comes first");
        await Shot("form-narrow");
        Usable("the look in less room");
        await PressCopy();
        Check(((Matrix.Shell.TestClipboard)host.Clipboard).GetText() is { } copied && copied.StartsWith("A Vevo ablak, a címe: „Új vásárló felvétele”\r\n", StringComparison.Ordinal) && copied.Contains("    Választógomb: „Készpénz” (optKp; be van jelölve", StringComparison.Ordinal), "its description can be copied: " + ((Matrix.Shell.TestClipboard)host.Clipboard).GetText());
        PressState(Reading.CodeButton);
        await Settle();
        Check(!FormLook.IsVisible && Reading.Editor.IsVisible, "a button leads to the text");
        PressState(Reading.LookButton);
        await Settle();
        Check(FormLook.IsVisible && !Reading.Editor.IsVisible, "and back");
        await Seek("cboVaros", "1 / 1");
        Check(Reading.Editor.IsVisible && VbaText.SelectedText == "cboVaros", "searching shows the text");
        await Seek("", "");
        Loc.Instance.SetLanguage("en");
        await Choose("Vevo");
        Check(FormLook.List.Items.Cast<FormItem>().Any(i => i.Title == "Button: “Mentés”"), "in English: " + FormLook.List.Items[1]);
        await Shot("form-english");
        Loc.Instance.SetLanguage("hu");
        _window.Width = 1380;
        await Settle(200);
        Shell.Back();
    }

    private async Task OtherWindows()
    {
        await OpenVba("vba-forms.xlsm");
        Book.VbaCommand.Execute(null);
        await Settle(200);
        foreach (var name in new[] { "Feszek", "Valasztas", "Gorgos", "Kepek" })
        {
            await Choose(name);
            await Settle(100);
            Check(FormLook.IsVisible && FormLook.Picture.ActualHeight > 100, name + " is seen");
            await Shot("form-" + name.ToLowerInvariant());
            await Shot("form-" + name.ToLowerInvariant() + "-alone", FormLook.Picture);
            // Everything that is there can be marked, wherever it is.
            foreach (var c in FormLook.Form.Window.All)
            {
                FormLook.Choose(c, reveal: true);
                Check(FormLook.Picture.PlaceOf(c) is not null, $"{name}: {c.Name} has a place");
            }
            await Settle();
        }
        Check(FormLook.Picture.Shows(OnForm("kep0")) && ((FormItem)FormLook.List.Items[1]).About.Contains(Loc.Get("VbaFact_Picture"), StringComparison.Ordinal), "pictures are shown: " + FormLook.List.Items[1]);
        FormLook.Choose(FormLook.Form.Window, false);
        await Settle();
        var seen = Seen(FormLook.Picture);
        var dots = new int[seen.PixelWidth * seen.PixelHeight];
        seen.CopyPixels(dots, seen.PixelWidth * 4, 0);
        Check(dots.Count(d => d == unchecked((int)0xFFC81E1E)) > 500 && dots.Count(d => d == unchecked((int)0xFF143CDC)) > 100, "in their own colours");
        Shell.Back();
    }

    private async Task MacrosWithClasses()
    {
        await OpenVba("vba-forms.xlsm");
        Book.VbaCommand.Execute(null);
        await Settle(200);
        await Choose("KosarProba");
        Same(Loc.Get("Vba_CanRun"), Reading.RunSays, "a macro with a class and a type can be run");
        Check(Reading.List.Items.Cast<VbaItem>().Any(i => i.Name == "Osszesen (Get)"), "a property says which part of it it is");
        PressButton(Reading.RunIt);
        await Asked(Loc.Get("Macro_AskTitle"), "it is asked");
        await Answer(0);
        await Until(() => IsFree && Shown("A1") == "2", "it has run: " + Shown("A1"));
        Same("750", Shown("B1").Replace(((char)160).ToString(), "").Split(' ', ',')[0], "with the right result");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Shown("A1") == "" && Shown("B1") == "", "and all is undone in one step");
    }

    private async Task WindowLooks()
    {
        await OpenVba("vba-forms.xlsm");
        foreach (var (theme, percent) in new[] { (ThemeChoice.Light, 250), (ThemeChoice.Dark, 100), (ThemeChoice.Dark, 175), (ThemeChoice.Neon, 100) })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Appearance.ApplyTheme(theme);
            var name = $"{theme}-{percent}".ToLowerInvariant();
            await Settle(250);
            Book.VbaCommand.Execute(null);
            await Settle(300);
            if (Reading.ListButton.IsVisible)
            {
                ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(Reading.ListButton)).Toggle();
                Reading.ListButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Settle();
            }
            await Choose("Vevo");
            await Settle(150);
            Check(FormLook.IsVisible && FormLook.Frame.ActualHeight > 80 && FormLook.Frame.ActualWidth > 300, $"the picture has room, {name}: {FormLook.Frame.ActualWidth:0} x {FormLook.Frame.ActualHeight:0}");
            await Shot($"form-look-{name}");
            Whole(Reading, "the look, " + name);
            Usable("the look, " + name);
            if (Reading.PartsButton.IsVisible)
            {
                PressState(Reading.PartsButton);
                await Settle();
                Check(FormLook.List.IsVisible && FormLook.List.ActualHeight > 80 && !FormLook.Frame.IsVisible, $"what is on it has a place of its own, {name}: {FormLook.List.ActualHeight:0}");
                FormLook.List.SelectedIndex = 3;
                await Settle();
                await Shot($"form-items-{name}");
                Whole(Reading, "what is on it, " + name);
                PressState(Reading.CodeButton);
                await Settle();
                Check(Reading.Editor.IsVisible && Reading.Editor.ActualHeight > 80, $"and the text, {name}: {Reading.Editor.ActualHeight:0}");
            }
            Shell.Back();
            await Settle();
        }
        host.Settings.Update(s => (s.Theme, s.TextScale) = (ThemeChoice.Light, 1));
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
    }

    /// <summary>For Windows the name of letters can also be a place to fetch them from. A name out of a file must never be one.</summary>
    private async Task LettersFromElsewhere()
    {
        var folder = Path.Combine(OutDir, "letters");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "consola.ttf"), Path.Combine(folder, "consola.ttf"), true);
        static string From(FontFamily f) => new Typeface(f, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var g) ? g.FontUri.LocalPath : "";
        foreach (var name in new[] { "file:///" + folder.Replace('\\', '/') + "/#Consolas", folder + "\\#Consolas", folder.Replace('\\', '/') + "/#Consolas" })
        {
            Check(From(new FontFamily(name)).StartsWith(OutDir, StringComparison.OrdinalIgnoreCase), "Windows itself would go there");
            Check(!From(FontNames.Family(name)).StartsWith(OutDir, StringComparison.OrdinalIgnoreCase), "but the program does not");
        }
        Check(From(FontNames.Family("Consolas")).EndsWith("consola.ttf", StringComparison.OrdinalIgnoreCase) && FontNames.IsPlain("Őszi Betű 2 (Félkövér)"), "ordinary names are what they were");
        // A cell with such a name is drawn, printed and typed into like any other.
        await NewBook();
        Fill("A1", ["idegen betű"]);
        Go("A1");
        Book.Editor.SetStyle(Sheet, [Matrix.Sheets.Model.Area.Of(0, 0)], new Matrix.Sheets.Model.StyleChange { FontName = @"\\nincs.invalid\betuk\#Valami" });
        await Settle();
        await Shot("form-letters");
        Type("más");
        await Settle();
        Same("más", Shown("A1"), "typed into it");
    }
}
