// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows.Input;
using Matrix.Sheets.Files;
using Matrix.Sheets.UI.Writing;
using Matrix.Shell.Localization;

namespace Matrix.App;

/// <summary>Workbooks of Excel 97 to 2003, and binary ones: opening them, and saving them as new ones.</summary>
internal sealed partial class UiTest
{
    private async Task OldFiles()
    {
        await Part("an old workbook", OldWorkbook);
        await Part("an old workbook with macros", OldWorkbookWithMacros);
        await Part("an old workbook with a password", OldWorkbookWithPassword);
        await Part("a binary workbook", BinaryFile);
        await Part("one that is too old", TooOld);
        await Part("looks of old workbooks", OldLooks);
    }

    private string OldFile(string name)
    {
        var path = Path.Combine(OutDir, name);
        File.Copy(Path.Combine(host.Paths.DataDir, name), path, true);
        return path;
    }

    private async Task OldWorkbook()
    {
        var path = OldFile("old.xls");
        var bytes = File.ReadAllBytes(path);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(400);
        Same(path, Shell.FilePath, "the old file is open");
        Check(Book.Notice is { } said && said.Contains(Loc.Get("Notice_Old"), StringComparison.Ordinal) && said.Contains(Loc.Get("Old_charts"), StringComparison.Ordinal), "it is said what it is, and what does not come along: " + Book.Notice);
        Check(!Book.Book.History.IsDirty, "nothing has been changed by opening it");
        Same("Élelmiszer|24 500|80 000", string.Join('|', Shown("A2"), Money("C2"), Money("C6")), "with its cells");
        Same("Ez egy régi jegyzet.", Sheet.Notes.At(1, 0)?.Text, "and its note");
        await Shot("old");
        Fill("C2", ["25000"]);
        Same("80 500", Money("C6"), "its formulas work");

        // Only a new file is ever written. The first time the user thinks better of it.
        var target = Path.Combine(OutDir, "old.xlsx");
        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Concern_OldTitle"), "before saving it is said what the new file will not have");
        Check(Shell.Dialog!.Text.Contains(Loc.Get("Old_charts"), StringComparison.Ordinal) && Shell.Dialog.Text.Contains("old.xlsx", StringComparison.Ordinal), "by name: " + Shell.Dialog.Text);
        await Settle(500);
        Usable("question before an old workbook is saved");
        await Shot("old-question");
        await Answer(-1);
        await Until(() => IsFree, "given up");
        Check(!File.Exists(target) && Shell.FilePath == path && Book.Book.History.IsDirty, "then nothing is saved");

        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Answer(0);
        await Until(() => File.Exists(target) && IsFree && !Book.Book.History.IsDirty, "saved as a new file");
        Same(target, Shell.FilePath, "and that is the open one now");
        Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "the old file is as it was");
        Same(80_500.0, XlsxReader.Read(File.ReadAllBytes(target), Loc.Instance.Texts.Culture).Sheets[0].ValueAt(5, 2).Number, "the new one has what was changed");
        Fill("C3", ["1000"]);
        Shell.SaveCommand.Execute(null);
        await Until(() => !Book.Book.History.IsDirty && IsFree, "saved again");
        Check(!Shell.HasDialog && _picker.Answers.Count == 0, "without any question");

        await NewBook();
        await Shell.OpenAsync(target);
        await Settle(300);
        Check(Book.Notice is null && Money("C6") == "50 500", "opened again it is a file like any other: " + Book.Notice);
    }

    private async Task OldWorkbookWithMacros()
    {
        var path = OldFile("old-macro.xls");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(400);
        Check(Book.HasVbaNotice, "its macros are noticed");
        Book.VbaCommand.Execute(null);
        await Until(() => Shell.Page is VbaPage, "they can be looked at");
        await Settle(300);
        await Shot("old-macros");
        Shell.Home();
        await Settle(100);

        // As a workbook without macros it would lose them: the better kind is offered, and what else is lost is still said.
        var target = Path.Combine(OutDir, "old-macro.xlsm");
        _picker.Answers.Enqueue(Path.ChangeExtension(target, ".xlsx"));
        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Concern_MacroTitle"), "a file without macros is asked about");
        await Answer(0);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Concern_OldTitle"), "then what else does not come along");
        await Answer(0);
        await Until(() => File.Exists(target) && IsFree, "saved with the macros");
        var again = XlsxReader.Read(File.ReadAllBytes(target), Loc.Instance.Texts.Culture);
        Check(XlsxWriter.HasMacros(again) && Matrix.Sheets.Vba.VbaProject.Of(again)!.Modules.Any(m => m.Text.Contains("HaviÖsszesítő", StringComparison.Ordinal)), "they are in the new file, letter for letter");
    }

    private async Task OldWorkbookWithPassword()
    {
        const string Password = "Régi Jelszó 7";
        var path = OldFile("old-locked.xls");
        await NewBook();
        var opening = Shell.OpenAsync(path);
        await Until(() => Shell.Dialog is { HasSecret: true }, "an old file asks for its password, too");
        await Settle(500);
        AskedSecret.Text = "rossz";
        await Answer(0);
        await Until(() => Shell.Dialog?.Wrong == Loc.Get("Password_Wrong"), "a wrong one is refused");
        AskedSecret.Text = Password;
        await Settle(500);
        Press(AskedSecret.Box, Key.Enter);
        await opening;
        await Settle(300);
        Check(Shell.FilePath == path && Money("C6") == "80 000" && Shell.IsProtected, "the right one opens it");
        var target = Path.Combine(OutDir, "old-locked.xlsx");
        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Answer(0);
        await Until(() => File.Exists(target) && IsFree, "saved as a new file");
        Same("80000", TextIn(Unlocked(target, Password), 5, 2), "with the same password, and the strong protection of today");
    }

    private async Task BinaryFile()
    {
        var path = OldFile("binary.xlsb");
        var bytes = File.ReadAllBytes(path);
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(400);
        Same(path, Shell.FilePath, "the binary file is open");
        Check(Book.Notice is { } said && said.Contains(Loc.Get("Notice_Binary"), StringComparison.Ordinal) && !said.Contains(Loc.Get("Notice_Old"), StringComparison.Ordinal) && said.Contains(Loc.Get("Old_views"), StringComparison.Ordinal), "it is said what it is, and what does not come along: " + Book.Notice);
        Check(!Book.Book.History.IsDirty, "nothing has been changed by opening it");
        Same("Élelmiszer|24 500|80 000", string.Join('|', Shown("A2"), Money("C2"), Money("C7")), "with its cells");
        Same("Kiadás", Book.Book.Tables.Single().Name, "its table");
        Same("Ez egy jegyzet.", Sheet.Notes.At(1, 0)?.Text, "its note");
        Check(Book.HasVbaNotice, "and its macros");
        await Shot("binary");
        Fill("C2", ["25000"]);
        Same("80 500", Money("C7"), "a formula that refers to the table works");

        // Only a new file is ever written.
        var target = Path.Combine(OutDir, "binary.xlsm");
        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Concern_OldTitle"), "before saving it is said what the new file will not have");
        Check(Shell.Dialog!.Text.Contains(Loc.Get("Old_views"), StringComparison.Ordinal) && Shell.Dialog.Text.Contains("binary.xlsm", StringComparison.Ordinal), "by name: " + Shell.Dialog.Text);
        await Settle(500);
        Usable("question before a binary workbook is saved");
        await Shot("binary-question");
        await Answer(0);
        await Until(() => File.Exists(target) && IsFree && !Book.Book.History.IsDirty, "saved as a new file");
        Same(target, Shell.FilePath, "and that is the open one now");
        Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "the binary file is as it was");
        var again = XlsxReader.Read(File.ReadAllBytes(target), Loc.Instance.Texts.Culture);
        Same(80_500.0, again.Sheets[0].ValueAt(6, 2).Number, "the new one has what was changed");
        Check(XlsxWriter.HasMacros(again) && again.Tables.Count == 1, "and the macros and the table");
        await NewBook();
        await Shell.OpenAsync(target);
        await Settle(300);
        Check(Book.Notice?.Contains(Loc.Get("Notice_Binary"), StringComparison.Ordinal) != true && Money("C7") == "80 500", "opened again it is a file like any other: " + Book.Notice);
    }

    private async Task TooOld()
    {
        var path = OldFile("older.xls");
        await NewBook();
        var opening = Shell.OpenAsync(path);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Open_Failed"), "a file of Excel 95 is not opened");
        Same(Loc.F("Open_OldFormat", "older.xls"), Shell.Dialog?.Text, "and the reason is said");
        await Shot("too-old");
        await Answer(-1);
        await opening;
        Check(!Shell.HasDialog && Shell.FilePath is null, "nothing else happens");
    }

    private async Task OldLooks()
    {
        var path = OldFile("old.xls");
        await NewBook();
        host.Settings.Update(s => s.TextScale = 2.5);
        (_window.Width, _window.Height) = (1366, 728);
        await Settle(300);
        await Shell.OpenAsync(path);
        await Settle(400);
        await Shot("old-large");
        Check(View.Grid.RectOf(1, 0) is not null, "with the largest letters on a small screen the sheet can still be seen");
        Type("Étel");
        await Settle(200);
        Same("Étel", Shown("A2"), "and written into");
        Book.CloseNoticeCommand.Execute(null);
        await Settle(200);
        // In a window as low as this the rows of the sheet come first; the bar with the content comes when it is asked for.
        for (var i = 0; i < 6 && !View.PlaceBox.IsFocused; i++)
        {
            View.NextPart(back: true);
            await Settle();
        }
        Check(View.FormulaBar.IsVisible && View.PlaceBox.IsFocused, "the bar with the content is there when it is asked for (F6)");
        View.FocusSheet();
        await Settle(200);
        var target = Path.Combine(OutDir, "old-large.xlsx");
        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Concern_OldTitle"), "the question");
        await Settle(500);
        Usable("the same question with the largest letters");
        await Shot("old-large-question");
        await Answer(0);
        await Until(() => File.Exists(target) && IsFree, "saved");
        host.Settings.Update(s => s.TextScale = 1);
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(200);
    }
}
