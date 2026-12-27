// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Windows;
using Matrix.Common.Files;
using Matrix.Common.Localization;
using Matrix.Common.Platform;
using Matrix.Common.Settings;
using Matrix.Shell.Views;

namespace Matrix.Shell;

/// <summary>
/// The running program: its folders, settings, modules and windows. Every document has a window of its own, all in one
/// process; starting the program again hands the file over to the copy that is running.
/// Command line: files to open, and for tests <c>--data-dir &lt;folder&gt;</c> (everything the program keeps stays in that
/// folder, the clipboard is left alone, and no address is opened).
/// </summary>
public sealed class ShellHost : IDisposable
{
    private readonly Application _app;
    private Mutex? _instance;
    private CancellationTokenSource? _pipe;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    public ShellHost(Application app, string[] args, IReadOnlyList<IDocumentModule> modules)
    {
        Current = this;
        _app = app;
        Modules = modules;
        app.DispatcherUnhandledException += (_, e) =>
        {
            ReportUnexpected(e.Exception);
            e.Handled = true;
        };
        var dir = Array.IndexOf(args, "--data-dir") is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        Paths = AppPaths.Default(dir);
        Arguments = [.. args.Where((a, n) => !a.StartsWith("--", StringComparison.Ordinal) && (n == 0 || args[n - 1] != "--data-dir"))];
        Settings = new SettingsStore(Paths.DataDir);
        Recovery = new RecoveryStore(Paths.RecoveryDir);
        Clipboard = Paths.IsTestMode ? new TestClipboard() : new WindowsClipboard();
        Picker = new WindowsFilePicker();
        Opener = Paths.IsTestMode ? new TestOpener() : new WindowsOpener();
        Spelling = new WindowsSpelling();
        Printing = Paths.IsTestMode ? new TestPrinting(Path.Combine(Paths.DataDir, "printed.xps")) : new WindowsPrinting();
        NoActivate = Environment.GetEnvironmentVariable("MATRIX_NO_ACTIVATE") == "1" || Environment.GetEnvironmentVariable("REPOSHELF_WINDOWS_NO_ACTIVATE") == "1";
        Texts.AddFrom(typeof(ShellHost).Assembly);
        foreach (var m in modules)
        {
            Texts.AddFrom(m.GetType().Assembly);
        }
        Appearance.Prepare();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Matrix.Shell;component/Styles.xaml", UriKind.Relative) });
        Loc.Instance.SetLanguage(Settings.Current.Language);
        Appearance.ApplyTheme(Settings.Current.Theme);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsChanged;
        app.SessionEnding += (_, _) =>
        {
            // Windows is being shut down: unsaved work is offered again at the next start.
            foreach (var w in Windows)
            {
                w.ViewModel.EndAside();
                // A macro that is waiting for an answer has changed things that nobody has agreed to yet: they are taken back.
                w.ViewModel.Document?.Interrupt();
                w.ViewModel.Document?.EndEditing();
                w.ViewModel.KeepForRecovery(force: true);
            }
        };
    }

    public static ShellHost? Current { get; private set; }

    /// <summary>For work that nobody waits for: should it fail, that is told and noted like everything else that was not expected.</summary>
    public static async void Watch(Task work)
    {
        try
        {
            await work;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ReportUnexpected(e);
        }
    }

    public AppPaths Paths { get; }

    public SettingsStore Settings { get; }

    public RecoveryStore Recovery { get; }

    public IReadOnlyList<IDocumentModule> Modules { get; }

    public IClipboard Clipboard { get; set; }

    public IFilePicker Picker { get; set; }

    /// <summary>Knows wrong words; tests put one of their own here.</summary>
    public ISpelling Spelling { get; set; }

    public IOpener Opener { get; }

    public IPrinting Printing { get; }

    /// <summary>Automated tests: windows open behind all others and take no keyboard focus from the user.</summary>
    public bool NoActivate { get; }

    public string[] Arguments { get; }

    public List<MainWindow> Windows { get; } = [];

    private void OnWindowsChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) =>
        _app.Dispatcher.BeginInvoke(() =>
        {
            if (Settings.Current.Theme == ThemeChoice.System)
            {
                Appearance.ApplyTheme(ThemeChoice.System);
            }
        });

    private string InstanceName
    {
        get
        {
            var user = WindowsIdentity.GetCurrent().User?.Value ?? "user";
            // A test copy runs beside the user's own copy without disturbing it.
            return "Matrix-" + user + (Paths.IsTestMode ? "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Paths.DataDir.ToLowerInvariant())))[..12] : "");
        }
    }

    /// <summary>False when another copy is running: it has been given the files, and this one has to end.</summary>
    public bool BecomeFirst()
    {
        _instance = new Mutex(true, InstanceName, out var first);
        if (first)
        {
            ListenForSecondStart();
            return true;
        }
        _instance.Dispose();
        _instance = null;
        try
        {
            using var client = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(3000);
            AllowSetForegroundWindow(-1);
            client.Write(Encoding.UTF8.GetBytes(string.Join('\n', Arguments.Select(Path.GetFullPath))));
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or ArgumentException)
        {
        }
        return false;
    }

    private void ListenForSecondStart()
    {
        _pipe = new CancellationTokenSource();
        var ct = _pipe.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(InstanceName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var files = (await reader.ReadToEndAsync(ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    await _app.Dispatcher.InvokeAsync(() => OpenAll(files));
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (IOException)
                {
                    await Task.Delay(500, CancellationToken.None);
                }
            }
        }, ct);
    }

    /// <summary>Each file in a window of its own; without files the start page.</summary>
    public void OpenAll(IReadOnlyList<string> files)
    {
        if (files.Count == 0)
        {
            NewWindow();
        }
        foreach (var f in files)
        {
            if (FindWindow(f) is { } open)
            {
                open.BringForward();
                continue;
            }
            var w = Windows.FirstOrDefault(x => x.ViewModel.Document is null && !x.ViewModel.IsBusy && !x.ViewModel.HasDialog) ?? NewWindow();
            _ = w.ViewModel.OpenAsync(f);
            w.BringForward();
        }
    }

    public MainWindow? FindWindow(string path) => Windows.Find(w => string.Equals(w.ViewModel.FilePath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));

    public MainWindow NewWindow()
    {
        var window = new MainWindow(new ShellViewModel(this)) { ShowActivated = !NoActivate };
        if (NoActivate)
        {
            window.SourceInitialized += (_, _) => window.SendToBottom();
        }
        else if (Windows.LastOrDefault() is { WindowState: WindowState.Normal } last)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = last.Left + 36;
            window.Top = last.Top + 36;
        }
        Windows.Add(window);
        window.Closed += (_, _) => Windows.Remove(window);
        window.Show();
        return window;
    }

    public void Dispose()
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnWindowsChanged;
        _pipe?.Cancel();
        _instance?.Dispose();
    }

    /// <summary>Unexpected errors are written to the log and shown briefly; the program keeps running, and unsaved work is put by.</summary>
    public static void ReportUnexpected(Exception e)
    {
        Log(e.ToString());
        if (Current is not { } host)
        {
            return;
        }
        host.UnexpectedErrors++;
        foreach (var w in host.Windows)
        {
            try
            {
                w.ViewModel.ShowToast(Loc.Get("Error_Unexpected"));
                w.ViewModel.KeepForRecovery(force: true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log(ex.ToString());
            }
        }
    }

    /// <summary>For tests.</summary>
    public int UnexpectedErrors { get; private set; }

    public static void Log(string text)
    {
        if (Current is not { } host)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(host.Paths.LogsDir);
            var log = Path.Combine(host.Paths.LogsDir, "errors.log");
            if (File.Exists(log) && new FileInfo(log).Length > 1_000_000)
            {
                File.Move(log, log + ".old", overwrite: true);
            }
            File.AppendAllText(log, $"{DateTimeOffset.Now:O} {text}\n\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
