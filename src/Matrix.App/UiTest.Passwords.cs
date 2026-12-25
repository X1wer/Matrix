// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Files;
using Matrix.Common.Settings;
using Matrix.Sheets.Files;
using Matrix.Sheets.UI;
using Matrix.Shell;
using Matrix.Shell.Localization;

namespace Matrix.App;

/// <summary>Files with a password: setting it, opening them, and that nothing without it gets onto the disk.</summary>
internal sealed partial class UiTest
{
    private const string Secret = "Őszi Körte 9", Other = "Másik jelszó";

    private SecretField AskedSecret => (SecretField)_window.FindName("DialogSecret");

    private PasswordViewModel PasswordPage => (PasswordViewModel)Shell.Page;

    private async Task Passwords()
    {
        await Part("a new password", NewPassword);
        await Part("opening with a password", OpenWithPassword);
        await Part("copies keep the secret", CopiesKeepTheSecret);
        await Part("a password for a file that had none", PasswordForAnOldFile);
        await Part("text files have no password", NoPasswordInText);
        await Part("strange protection", StrangeProtection);
        await Part("looks of the password page", PasswordLooks);
        NothingIsToldAnywhere();
    }

    /// <summary>The bytes of the workbook in a file with this password; null when it has another one, or none.</summary>
    private static byte[]? Unlocked(string path, string password)
    {
        try
        {
            var bytes = SafeFile.ReadAll(path);
            return ProtectedFile.IsOne(bytes) ? ProtectedFile.Read(bytes).Open(password) : null;
        }
        catch (IOException)
        {
            // A copy that is being renewed at this moment.
            return null;
        }
    }

    private static string TextIn(byte[]? workbook, int row, int col) => workbook is null ? "(closed)" : XlsxReader.Read(workbook, Loc.Instance.Texts.Culture).Sheets[0].ValueAt(row, col).ToString()!;

    private async Task SetPassword(string first, string second)
    {
        PasswordPage.First = first;
        PasswordPage.Second = second;
        PasswordPage.SetCommand.Execute(null);
        await Settle(100);
    }

    private async Task NewPassword()
    {
        await NewBook();
        Fill("A1", ["Bankszámla", "Egyenleg"], ["Megtakarítás", "123456"]);
        Shell.MenuCommand.Execute(null);
        await Settle(200);
        var tile = All<Button>((DependencyObject)_window.FindName("PageHost")).Single(b => ReferenceEquals(b.Command, Shell.PasswordCommand));
        Same(Loc.Get("Menu_Password"), NameOf(tile), "the menu has a button for it");
        await Shot("menu");
        PressButton(tile);
        await Settle(200);
        Check(Shell.Page is PasswordViewModel && !PasswordPage.IsProtected, "the page of the password");
        await Until(() => ReferenceEquals(Focused, All<SecretField>((DependencyObject)_window.FindName("PageHost")).First().Box), "one can type at once: " + Focused);
        Usable("password page");
        await Shot("password-page");
        await SetPassword("", "");
        Same(Loc.Get("Password_Empty"), PasswordPage.Wrong, "without a password nothing is set");
        await SetPassword(Secret, "");
        Same(Loc.Get("Password_Again"), PasswordPage.Wrong, "it is typed twice");
        await SetPassword(Secret, Secret.ToLowerInvariant());
        Same(Loc.Get("Password_Different"), PasswordPage.Wrong, "and both times the same");
        Same(Loc.Get("Password_Different"), Live.LastTold, "a screen reader says so");
        Check(!Shell.IsProtected && Shell.Page is PasswordViewModel, "nothing has happened yet");

        // What is typed is there as dots and as letters.
        var fields = All<SecretField>((DependencyObject)_window.FindName("PageHost")).ToList();
        Same(2, fields.Count, "two fields");
        ((PasswordBox)fields[1].Box).Password = Secret;
        await Settle();
        Same(Secret, PasswordPage.Second, "what is typed arrives");
        fields[0].Begin();
        PasswordPage.IsShown = true;
        await Settle();
        Check(fields.All(f => f.Box is TextBox { IsVisible: true } box && box.Text == Secret), "the letters can be seen when that is wanted");
        Check(ReferenceEquals(Focused, fields[0].Box), "the keyboard stays in the field: " + Focused);
        await Shot("password-letters");
        ((TextBox)fields[0].Box).Text = Secret + "x";
        PasswordPage.IsShown = false;
        await Settle();
        Check(PasswordPage.First == Secret + "x" && fields[0].Box is PasswordBox { IsVisible: true } dots && dots.Password == Secret + "x", "and hidden again, with what was changed");

        // First without a name for the file: saving is given up, the password stays.
        _picker.Answers.Enqueue(null);
        await SetPassword(Secret, Secret);
        await Until(() => IsFree && !Shell.HasDialog, "saving was given up");
        await Settle(200);
        Check(Shell.IsProtected && Shell.IsPasswordNew && Book.Book.History.IsDirty && Shell.IsDocumentShown, "the password waits for the file");
        Same(Loc.Get("Password_Later"), Shell.Toast, "and that is said");
        var path = Path.Combine(OutDir, "titkos.xlsx");
        _picker.Answers.Enqueue(path);
        Shell.SaveCommand.Execute(null);
        await Until(() => File.Exists(path) && IsFree, "saved with the password");
        await Settle(200);
        Same(Loc.F("Save_DoneProtected", "titkos.xlsx"), Shell.Toast, "it is said that it is protected");
        Check(!Book.Book.History.IsDirty && !Shell.IsPasswordNew, "nothing is left to save");
        Check(Unlocked(path, Secret.ToLowerInvariant()) is null, "another password does not open the file");
        Same("123456", TextIn(Unlocked(path, Secret), 1, 1), "the right one does");
        Shell.MenuCommand.Execute(null);
        await Settle(200);
        Same(Loc.Get("Menu_PasswordSet"), NameOf(All<Button>((DependencyObject)_window.FindName("PageHost")).Single(b => ReferenceEquals(b.Command, Shell.PasswordCommand))), "the menu says that it has one");
        Shell.PasswordCommand.Execute(null);
        await Settle(200);
        Same(Loc.Get("Password_Has"), PasswordPage.State, "and so does the page");
        Same("", PasswordPage.First + PasswordPage.Second, "but not which");
        Usable("password page of a protected file");
        await Shot("password-is-set");
        Shell.Home();
        await Settle();
    }

    private async Task OpenWithPassword()
    {
        var path = Path.Combine(OutDir, "titkos.xlsx");
        await NewBook();
        Shell.OpenPathCommand.Execute(path);
        await Until(() => Shell.Dialog is { HasSecret: true }, "opening asks for the password");
        await Settle(300);
        Check(ReferenceEquals(Focused, AskedSecret.Box) && AskedSecret.Box is PasswordBox, "the keyboard is in the field: " + Focused);
        Usable("question for the password");
        await Shot("password-asked");
        await Answer(0);
        await Until(() => Shell.Dialog is { Wrong: not null }, "without one it asks again");
        Same(Loc.Get("Password_Empty"), Shell.Dialog?.Wrong, "with the reason");
        await Settle(600);
        ((PasswordBox)AskedSecret.Box).Password = "rossz";
        // The key of the field, not the button.
        Press(AskedSecret.Box, Key.Enter);
        await Until(() => Shell.Dialog?.Wrong == Loc.Get("Password_Wrong"), "a wrong one is said to be wrong");
        await Settle(200);
        Same("rossz", AskedSecret.Text, "what was typed is still there, to look at it");
        ((CheckBox)_window.FindName("DialogShow")).IsChecked = true;
        await Settle();
        Check(AskedSecret.Box is TextBox { Text: "rossz" }, "with its letters");
        await Shot("password-wrong");
        await Answer(-1);
        await Settle(200);
        Check(Shell.FilePath is null && !Shell.HasDialog, "giving up opens nothing");
        Shell.OpenPathCommand.Execute(path);
        await Until(() => Shell.Dialog is { HasSecret: true }, "asked again another time");
        await Settle(600);
        Check(AskedSecret.Box is PasswordBox && AskedSecret.Text.Length == 0, "with dots and an empty field");
        ((PasswordBox)AskedSecret.Box).Password = Secret;
        Press(AskedSecret.Box, Key.Enter);
        await Until(() => Shell.FilePath == path && !Shell.IsBusy, "the right one opens it");
        await Settle(300);
        Same("123456", Shown("B2"), "with everything in it");
        Check(Shell.IsProtected && !Book.Book.History.IsDirty, "it goes on being protected");

        // Changed and saved: the same password, and the original is kept, closed.
        Fill("B2", ["222"]);
        Shell.SaveCommand.Execute(null);
        await Until(() => !Book.Book.History.IsDirty && IsFree, "saved without a question");
        Check(!Shell.HasDialog, "nobody is asked for the password again");
        Same("222", TextIn(Unlocked(path, Secret), 1, 1), "saved with the same password");
        var kept = Directory.GetFiles(host.Paths.BackupDir, "*titkos.xlsx").Order(StringComparer.Ordinal).Last();
        Same("123456", TextIn(Unlocked(kept, Secret), 1, 1), "the original was put aside, with its password");

        // Another password, and none.
        Shell.PasswordCommand.Execute(null);
        await Settle(200);
        await SetPassword(Other, Other);
        await Until(() => IsFree && Unlocked(path, Other) is not null, "changed in the file at once");
        Check(Unlocked(path, Secret) is null, "the old one is worth nothing any more");
        Shell.PasswordCommand.Execute(null);
        await Settle(200);
        PasswordPage.RemoveCommand.Execute(null);
        await Answer(-1);
        Check(Shell.IsProtected && Shell.Page is PasswordViewModel, "thinking it over leaves the password there");

        // Taking it away does not work now, because another program holds the file.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            PasswordPage.RemoveCommand.Execute(null);
            await Answer(0);
            await Until(() => Shell.Dialog?.Title == Loc.Get("Save_Failed"), "saving fails");
            await Answer(-1);
            await Settle(300);
        }
        Check(!Shell.IsProtected && Shell.IsPasswordNew && Unlocked(path, Other) is not null, "the file still has its password");
        Check(Copies() is { Length: > 0 } copies && copies.All(c => Unlocked(c, Other) is not null), "and as long as it has, the recovery copy has it, too");
        Shell.PasswordCommand.Execute(null);
        await Settle(200);
        Same(Loc.Get("Password_StillThere"), PasswordPage.State, "the page says how things are");
        Shell.Home();
        Shell.SaveCommand.Execute(null);
        await Until(() => !Book.Book.History.IsDirty && IsFree, "saved without one");
        Same("222", TextIn(File.ReadAllBytes(path), 1, 1), "now everybody can open it");
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(200);
        Check(!Shell.HasDialog && Shown("B2") == "222", "without a question");
    }

    private string[] Copies() => Directory.Exists(host.Paths.RecoveryDir) ? Directory.GetFiles(host.Paths.RecoveryDir, "*.xls?") : [];

    private async Task CopiesKeepTheSecret()
    {
        await NewBook();
        foreach (var old in Copies())
        {
            File.Delete(old);
        }
        Fill("A1", ["Ez még nem titok"]);
        Shell.KeepForRecovery(force: true);
        Check(Copies() is [var open] && !ProtectedFile.IsOne(File.ReadAllBytes(open)), "a copy without a password, as long as there is none");
        _picker.Answers.Enqueue(null);
        Shell.PasswordCommand.Execute(null);
        await Settle(100);
        await SetPassword(Secret, Secret);
        await Until(() => IsFree && Shell.IsProtected, "the password is set, but not saved");
        await Settle(200);
        Check(Copies() is [var closed] && Unlocked(closed, Secret) is not null, "the open copy is gone, and there is one with the password");
        Fill("A2", ["Titok"]);
        Shell.Keep(aside: true);
        await Until(() => Copies() is [var one] && TextIn(Unlocked(one, Secret), 1, 0) == "Titok", "so are those made in the background");

        // The program has crashed.
        var info = Directory.GetFiles(host.Paths.RecoveryDir, "*.json").Single(f => Path.GetFileNameWithoutExtension(f) == Path.GetFileNameWithoutExtension(Copies()[0]));
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(info))!;
        File.Copy(Copies()[0], Path.Combine(host.Paths.RecoveryDir, "crashed-secret.xlsx"), true);
        node["ProcessStart"] = 1;
        File.WriteAllText(Path.Combine(host.Paths.RecoveryDir, "crashed-secret.json"), node.ToJsonString());
        await NewBook();
        var work = host.Recovery.Find().Single(w => w.Id == "crashed-secret");
        var opening = Shell.RecoverAsync(work);
        await Until(() => Shell.Dialog is { HasSecret: true }, "work that was left over asks for its password");
        await Answer(-1);
        await opening;
        Check(host.Recovery.Find().Any(w => w.Id == "crashed-secret"), "without it, it stays where it is");
        opening = Shell.RecoverAsync(work);
        await Until(() => Shell.Dialog is { HasSecret: true }, "and can be tried again");
        AskedSecret.Text = Secret;
        await Answer(0);
        await opening;
        await Settle(200);
        Check(Shown("A2") == "Titok" && Shell.IsProtected && Book.Book.History.IsDirty, "recovered, with its password");
        Check(Copies().All(c => ProtectedFile.IsOne(File.ReadAllBytes(c))), "no open copy anywhere");

        // Windows is being shut down.
        Fill("A3", ["utolsó"]);
        var window = _window;
        _window = host.NewWindow();
        typeof(Window).GetMethod("InternalClose", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, [false, true]);
        await Settle(200);
        Check(Copies() is { Length: > 0 } last && last.All(c => ProtectedFile.IsOne(File.ReadAllBytes(c))) && last.Any(c => TextIn(XlsxOrNull(c), 2, 0) == "utolsó"), "work put by at the end is closed, too");
        await NewBook();
    }

    private static byte[]? XlsxOrNull(string path) => Unlocked(path, Secret);

    private async Task PasswordForAnOldFile()
    {
        await NewBook();
        Fill("A1", ["nyílt"]);
        var path = Path.Combine(OutDir, "regi-nyilt.xlsx");
        File.WriteAllBytes(path, XlsxWriter.Write(Book.Book));
        await NewBook();
        await Shell.OpenAsync(path);
        Shell.PasswordCommand.Execute(null);
        await Settle(200);
        await SetPassword(Secret, Secret);
        await Until(() => IsFree && Unlocked(path, Secret) is not null, "an old file gets a password at once");
        var kept = Directory.GetFiles(host.Paths.BackupDir, "*regi-nyilt.xlsx");
        Check(kept.Length == 1 && TextIn(Unlocked(kept[0], Secret), 0, 0) == "nyílt", "its original is put aside with the same password, not open");
        Check(Directory.GetFiles(OutDir, "*" + SafeFile.TempMark).Length == 0, "no temporary file is left");
    }

    private async Task NoPasswordInText()
    {
        // The file of before: it has a password.
        var csv = Path.Combine(OutDir, "titkos.csv");
        _picker.Answers.Enqueue(csv);
        _picker.Answers.Enqueue(null);
        Shell.SaveAsCommand.Execute(null);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Password_LostTitle"), "a text file cannot keep the secret, and that is asked");
        await Settle(200);
        Usable("question about the lost password");
        await Shot("password-lost");
        await Answer(0);
        await Until(() => IsFree, "the safer way leads back to the choice of a name");
        Same("titkos.xlsx", _picker.Offered, "as a kind of file that can have one");
        Check(!File.Exists(csv), "nothing was written");
        _picker.Answers.Enqueue(csv);
        Shell.SaveAsCommand.Execute(null);
        await Answer(1);
        // What else a text file does not keep.
        await Answer(1);
        await Until(() => File.Exists(csv) && IsFree && !Shell.HasDialog, "with a clear yes it is written");
        Check(File.ReadAllText(csv).Contains("nyílt") && Shell.IsProtected, "the document itself keeps its password");
        Fill("A2", ["több"]);
        Shell.KeepForRecovery(force: true);
        Check(Copies().Any(c => TextIn(XlsxOrNull(c), 1, 0) == "több"), "and so do its copies");
        await NewBook();
    }

    private async Task StrangeProtection()
    {
        byte[] Changed(byte[] file, Func<string, string> change)
        {
            var box = CompoundFile.Read(file);
            var info = box.Bytes(box.Find("EncryptionInfo")!, 1 << 20, out _);
            return CompoundWriter.Write([("EncryptionInfo", [.. info.AsSpan(0, 8), .. Encoding.UTF8.GetBytes(change(Encoding.UTF8.GetString(info.AsSpan(8))))]), ("EncryptedPackage", box.Bytes(box.Find("EncryptedPackage")!, int.MaxValue, out _))]);
        }
        var closed = ProtectedFile.Make(XlsxWriter.Write(Book.Book), Secret);
        var path = Path.Combine(OutDir, "ceges.xlsx");
        File.WriteAllBytes(path, Changed(closed, x => x.Replace("keyEncryptor/password", "keyEncryptor/certificate")));
        Shell.OpenPathCommand.Execute(path);
        await Until(() => Shell.Dialog?.Text == Loc.F("Open_Encrypted", "ceges.xlsx"), "a protection that is not known is said to be that");
        await Answer(-1);
        path = Path.Combine(OutDir, "lassu.xlsx");
        File.WriteAllBytes(path, Changed(closed, x => x.Replace("spinCount=\"100000\"", "spinCount=\"3000000\"")));
        Shell.OpenPathCommand.Execute(path);
        // Windows' own virus scanner tries such a file with the password everybody knows before it lets anybody read it: with ten million
        // rounds that takes half a minute, whatever program opens it.
        for (var i = 0; i < 200 && Shell.Dialog is null; i++)
        {
            await Task.Delay(300);
        }
        await Until(() => Shell.Dialog is { HasSecret: true }, "a file that asks for very many rounds");
        AskedSecret.Text = Secret;
        await Answer(0);
        await Until(() => Shell.IsBusy && Shell.CanStop, "can take long, and can be stopped");
        await Shot("password-slow");
        Shell.StopCommand?.Execute(null);
        await Until(() => Shell.Dialog is { HasSecret: true, Wrong: null } && !Shell.IsBusy, "then it asks again");
        await Answer(-1);
        // One letter of the content is another one: the password is right, and still it must not be opened.
        var whole = CompoundFile.Read(closed);
        var data = whole.Bytes(whole.Find("EncryptedPackage")!, int.MaxValue, out _);
        data[data.Length / 2] ^= 1;
        path = Path.Combine(OutDir, "serult-titkos.xlsx");
        File.WriteAllBytes(path, CompoundWriter.Write([("EncryptionInfo", whole.Bytes(whole.Find("EncryptionInfo")!, 1 << 20, out _)), ("EncryptedPackage", data)]));
        Shell.OpenPathCommand.Execute(path);
        await Until(() => Shell.Dialog is { HasSecret: true }, "a damaged one asks, too");
        AskedSecret.Text = Secret;
        await Answer(0);
        await Until(() => Shell.Dialog is { HasSecret: false }, "with the right password it is noticed");
        Same(Loc.F("Open_Damaged", "serult-titkos.xlsx"), Shell.Dialog?.Text, "and said to be damaged");
        await Answer(-1);
        // Encrypted without anybody having chosen a password: opened without a question.
        path = Path.Combine(OutDir, "gyari.xlsx");
        File.WriteAllBytes(path, ProtectedFile.Make(XlsxWriter.Write(Book.Book), "VelvetSweatshop"));
        await Shell.OpenAsync(path);
        await Settle(200);
        Check(Shell.FilePath == path && !Shell.HasDialog && !Shell.IsProtected, "the password everybody knows is not asked for");
        await NewBook();
    }

    private static bool IsSeen(FrameworkElement what, FrameworkElement within)
    {
        var at = what.TransformToAncestor(within).TransformBounds(new Rect(what.RenderSize));
        return at.Top >= -1 && at.Bottom <= within.ActualHeight + 1 && at.Right <= within.ActualWidth + 1;
    }

    private async Task PasswordLooks()
    {
        var path = Path.Combine(OutDir, "szep.xlsx");
        File.WriteAllBytes(path, ProtectedFile.Make(XlsxWriter.Write(Book.Book), Secret));
        foreach (var (name, scale, width, height, theme) in new[] { ("large-letters", 2.5, 1366, 728, ThemeChoice.Light), ("neon", 1.0, 1366, 728, ThemeChoice.Neon), ("narrow", 1.0, 560, 700, ThemeChoice.Dark) })
        {
            host.Settings.Update(s => (s.TextScale, s.Theme) = (scale, theme));
            Appearance.ApplyTheme(theme);
            (_window.Width, _window.Height) = (width, height);
            await Settle(200);
            Shell.PasswordCommand.Execute(null);
            await Settle(300);
            PasswordPage.First = "x";
            PasswordPage.SetCommand.Execute(null);
            await Settle(200);
            var reason = All<TextBlock>((DependencyObject)_window.FindName("PageHost")).Single(t => t.IsVisible && t.Text == PasswordPage.Wrong);
            Check(IsSeen(reason, All<ScrollViewer>((DependencyObject)_window.FindName("PageHost")).First(s => s.IsAncestorOf(reason))), $"why it cannot be set is seen on the page, {name}");
            await Shot($"password-page-{name}");
            Usable($"password page, {name}");
            Shell.Home();
            Shell.OpenPathCommand.Execute(path);
            await Until(() => Shell.Dialog is { HasSecret: true }, "asked, " + name);
            await Settle(600);
            AskedSecret.Text = "x";
            await Answer(0);
            await Until(() => Shell.Dialog is { Wrong: not null }, "wrong, " + name);
            await Settle(300);
            var root = (FrameworkElement)_window.FindName("DialogScroll");
            Check(IsSeen(AskedSecret.Box, root), $"the field can be seen, {name}");
            Check(IsSeen((FrameworkElement)_window.FindName("DialogWrong"), root), $"and why it is asked again, {name}");
            await Shot($"password-asked-{name}");
            Usable($"question for the password, {name}");
            await Answer(-1);
        }
        host.Settings.Update(s => (s.TextScale, s.Theme) = (1, ThemeChoice.Light));
        Appearance.ApplyTheme(ThemeChoice.Light);
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(200);
    }

    /// <summary>Whatever the program has written: neither password stands in it.</summary>
    private void NothingIsToldAnywhere()
    {
        var files = Directory.GetFiles(host.Paths.DataDir, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith("report.txt", StringComparison.Ordinal)).ToList();
        var found = files.Where(f => SafeFile.ReadAll(f) is var bytes && new[] { Secret, Other }.Any(s => new[] { Encoding.UTF8, Encoding.Unicode }.Any(e => bytes.AsSpan().IndexOf(e.GetBytes(s)) >= 0))).ToList();
        Check(files.Count > 10 && found.Count == 0, $"no password in any of {files.Count} files: {string.Join(", ", found.Select(Path.GetFileName))}");
        Check(!new DialogQuestion("Cím", "Szöveg", [], null, null) { Field = Secret, IsSecret = true }.ToString().Contains(Secret, StringComparison.Ordinal), "a question does not give away what is typed");
    }
}
