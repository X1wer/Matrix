// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using Matrix.Common.Files;
using Matrix.Common.Settings;

namespace Matrix.Shell;

public sealed record NewTile(string Glyph, string Text, IDocumentModule Module);

/// <summary>A template on the start page.</summary>
public sealed record TemplateTile(DocumentTemplate Template, IDocumentModule Module)
{
    public string Glyph => Template.Glyph;

    public string Name => Loc.Get(Template.NameKey);

    public string Text => Loc.Get(Template.TextKey);
}

public sealed record RecentFile(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);

    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}

public sealed record RecoveredItem(RecoveredWork Work)
{
    public string Text => Loc.F("Recovery_Item", Work.Title, Work.SavedAt);
}

/// <summary>The start page, and while a document is open the "Menu" page: new, open, save, print, settings.</summary>
public sealed class MenuViewModel : ObservableObject, IPage
{
    private readonly ShellViewModel _shell;

    public MenuViewModel(ShellViewModel shell)
    {
        _shell = shell;
        RecoverCommand = new AsyncCommand(async i =>
        {
            await _shell.RecoverAsync(((RecoveredItem)i!).Work);
            Refresh();
        });
        DiscardCommand = new AsyncCommand(async i =>
        {
            var work = ((RecoveredItem)i!).Work;
            if (await _shell.AskAsync(Loc.Get("Recovery_DiscardTitle"), Loc.F("Recovery_DiscardText", work.Title), [Loc.Get("Recovery_Discard")]) == 0)
            {
                _shell.Host.Recovery.Remove(work.Id);
                Refresh();
            }
        });
        Refresh();
    }

    public ShellViewModel Shell => _shell;

    public string Title => Loc.Get(HasDocument ? "Menu_Title" : "App_Name");

    public bool HasDocument => _shell.Document is not null;

    public string PasswordText => Loc.Get(_shell.IsProtected ? "Menu_PasswordSet" : "Menu_Password");

    public IReadOnlyList<NewTile> NewTiles => [.. _shell.Host.Modules.Select(m => new NewTile(m.Glyph, Loc.Get(m.NewKey), m))];

    public IReadOnlyList<TemplateTile> Templates => [.. _shell.Host.Modules.SelectMany(m => m.Templates.Select(t => new TemplateTile(t, m)))];

    public IReadOnlyList<RecentFile> Recent { get; private set; } = [];

    public IReadOnlyList<RecoveredItem> Recovered { get; private set; } = [];

    public ICommand RecoverCommand { get; }

    public ICommand DiscardCommand { get; }

    public void Refresh()
    {
        Recent = [.. _shell.Host.Settings.Current.RecentFiles.Select(p => new RecentFile(p))];
        Recovered = [.. _shell.Host.Recovery.Find().Select(w => new RecoveredItem(w))];
        RaiseAll();
    }

    public void Leave()
    {
    }
}

/// <summary>Opening files and folders with Windows.</summary>
public static class Explorer
{
    public static void ShowFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>The settings page: every change applies at once.</summary>
public sealed class SettingsViewModel : ObservableObject, IPage
{
    private readonly ShellViewModel _shell;

    public SettingsViewModel(ShellViewModel shell)
    {
        _shell = shell;
        RelayCommand.MadeFor(shell);
        SmallerCommand = new RelayCommand(() => TextPercent -= 10, () => TextPercent > (int)Math.Round(AppSettings.MinTextScale * 100));
        LargerCommand = new RelayCommand(() => TextPercent += 10, () => TextPercent < (int)Math.Round(AppSettings.MaxTextScale * 100));
        ResetTextCommand = new RelayCommand(() => TextPercent = 100, () => TextPercent != 100);
        ShowBackupsCommand = new RelayCommand(() => Explorer.ShowFolder(shell.Host.Paths.BackupDir), () => !shell.Host.Paths.IsTestMode);
        ModuleViews = [.. shell.Host.Modules.Select(m => m.SettingsView(shell.Host)).OfType<FrameworkElement>()];
    }

    public string Title => Loc.Get("Common_Settings");

    public void Leave()
    {
    }

    public ShellViewModel Shell => _shell;

    private AppSettings S => _shell.Host.Settings.Current;

    private void Change(Action<AppSettings> change, string name)
    {
        _shell.Host.Settings.Update(change);
        Raise(name);
    }

    public int TextPercent
    {
        get => (int)Math.Round(S.ClampedTextScale * 100);
        set
        {
            var v = Math.Clamp(value, (int)Math.Round(AppSettings.MinTextScale * 100), (int)Math.Round(AppSettings.MaxTextScale * 100));
            Change(s => s.TextScale = v / 100.0, nameof(TextPercent));
            Raise(nameof(TextPercentText));
        }
    }

    public string TextPercentText => Loc.F("Settings_TextSizeValue", TextPercent);

    public TextWeight Weight
    {
        get => S.TextWeight;
        set => Change(s => s.TextWeight = value, nameof(Weight));
    }

    public IconSize IconSize
    {
        get => S.IconSize;
        set => Change(s => s.IconSize = value, nameof(IconSize));
    }

    public ThemeChoice Theme
    {
        get => S.Theme;
        set
        {
            Change(s => s.Theme = value, nameof(Theme));
            Appearance.ApplyTheme(value);
        }
    }

    public string Language
    {
        get => S.Language;
        set
        {
            Change(s => s.Language = value, nameof(Language));
            Loc.Instance.SetLanguage(value);
            RaiseAll();
        }
    }

    public bool KeepOriginals
    {
        get => S.KeepOriginals;
        set => Change(s => s.KeepOriginals = value, nameof(KeepOriginals));
    }

    public IReadOnlyList<FrameworkElement> ModuleViews { get; }

    public ICommand SmallerCommand { get; }

    public ICommand LargerCommand { get; }

    public ICommand ResetTextCommand { get; }

    public ICommand ShowBackupsCommand { get; }
}

/// <summary>The page where the document gets a password, another one, or none any more.</summary>
public sealed class PasswordViewModel : ObservableObject, IPage
{
    private readonly ShellViewModel _shell;

    public PasswordViewModel(ShellViewModel shell)
    {
        _shell = shell;
        SetCommand = new AsyncCommand(SetAsync);
        RemoveCommand = new AsyncCommand(async () =>
        {
            if (await _shell.AskAsync(Loc.Get("Password_RemoveTitle"), Loc.Get("Password_RemoveText"), [Loc.Get("Password_RemoveGo")]) == 0)
            {
                await _shell.SetPasswordAsync(null);
            }
        });
    }

    public string Title => Loc.Get("Password_Title");

    public bool IsProtected => _shell.IsProtected;

    public string Glyph => char.ConvertFromUtf32(IsProtected ? 0xE72E : 0xE785);

    /// <summary>How things are; what has been changed is only in the file after saving.</summary>
    public string State => Loc.Get((_shell.IsProtected, _shell.IsPasswordNew) switch
    {
        (true, false) => "Password_Has",
        (true, true) => "Password_NotYet",
        (false, false) => "Password_None",
        (false, true) => "Password_StillThere",
    });

    public string SetText => Loc.Get(IsProtected ? "Password_Change" : "Password_Set");

    public string First
    {
        get;
        set => Set(ref field, value);
    } = "";

    public string Second
    {
        get;
        set => Set(ref field, value);
    } = "";

    public bool IsShown
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>Why it cannot be set like that.</summary>
    public string? Wrong
    {
        get;
        private set => Set(ref field, value);
    }

    public ICommand SetCommand { get; }

    public ICommand RemoveCommand { get; }

    private async Task SetAsync()
    {
        // The same words once more are to be heard once more.
        Wrong = null;
        if (First.Length == 0)
        {
            Wrong = Loc.Get("Password_Empty");
            return;
        }
        if (First != Second)
        {
            Wrong = Loc.Get(Second.Length == 0 ? "Password_Again" : "Password_Different");
            return;
        }
        await _shell.SetPasswordAsync(First);
    }

    public void Leave() => First = Second = "";
}

/// <summary>Version, privacy, licences.</summary>
public sealed class AboutViewModel : ObservableObject, IPage
{
    private string? _shownText;

    public AboutViewModel(ShellViewModel shell)
    {
        Shell = shell;
        ShowLicensesCommand = new RelayCommand(() => ShownText = ShownText == Notices ? null : Notices);
        ShowGplCommand = new RelayCommand(() => ShownText = ShownText == Gpl ? null : Gpl);
    }

    public ShellViewModel Shell { get; }

    public string Title => Loc.Get("Common_About");

    public void Leave()
    {
    }

    public string Version => Loc.F("About_Version",
        typeof(AboutViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]);

    public ICommand ShowLicensesCommand { get; }

    public ICommand ShowGplCommand { get; }

    /// <summary>The licence text that is open, if any.</summary>
    public string? ShownText
    {
        get => _shownText;
        private set => Set(ref _shownText, value);
    }

    private static string Notices => Resource("Matrix.THIRD_PARTY_NOTICES.md");

    private static string Gpl => Resource("Matrix.LICENSE");

    private static string Resource(string name)
    {
        using var stream = Assembly.GetEntryAssembly()?.GetManifestResourceStream(name);
        if (stream is null)
        {
            return "";
        }
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
