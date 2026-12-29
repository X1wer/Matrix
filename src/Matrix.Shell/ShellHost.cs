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
        Arguments = [.. args.Where((a, n) => !a.StartsWith("--", StringComparison.Ordinal) && (n == 0 || args[n - 1] is not ("--data-dir" or After or Times)))];
        (_after, _times) = (NumberAt(args, After), NumberAt(args, Times));
        if (_times > 1)
        {
            // It has happened twice in a row: what is drawn without the graphics card is slower, but depends on less.
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }
        Settings = new SettingsStore(Paths.DataDir);
        Recovery = new RecoveryStore(Paths.RecoveryDir);
        Clipboard = Paths.IsTestMode ? new TestClipboard() : new WindowsClipboard();
        Picker = new WindowsFilePicker();
        Opener = Paths.IsTestMode ? new TestOpener() : new WindowsOpener();
        Spelling = new WindowsSpelling();
        Words = new SpellWatch(() => Spelling, act => app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, act));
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
        // Windows is being shut down: unsaved work is offered again at the next start.
        app.SessionEnding += (_, _) => PutBy();
        _look.Tick += (_, _) => LookAtPicture();
        _look.Start();
    }

    /// <summary>All unsaved work is put by, as far as it goes; false when some of it could not be.</summary>
    private bool PutBy()
    {
        foreach (var w in Windows.ToList())
        {
            // A macro that is waiting for an answer has changed things that nobody has agreed to yet: they are taken back.
            foreach (var step in (Action[])[w.ViewModel.EndAside, () => w.ViewModel.Document?.Interrupt(), () => w.ViewModel.Document?.EndEditing(), () => w.ViewModel.KeepForRecovery(force: true)])
            {
                try
                {
                    step();
                }
                catch (Exception e) when (e is not OutOfMemoryException || LostPicture.IsMeantBy(e))
                {
                    // What goes wrong in one window must not cost the work in the others.
                    Log("putting work by: " + e);
                }
            }
        }
        return Windows.All(w => w.ViewModel.IsKept);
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

    public IFilePicker Picker { get => _picker; set => _picker = new WatchedPicker(this, value); }

    private IFilePicker _picker = null!;

    /// <summary>A window of Windows for choosing a file is open. Nobody is to begin anything with the workbooks meanwhile: what happens to the chosen file goes on where it was left.</summary>
    public bool IsPicking { get; private set; }

    private sealed class WatchedPicker(ShellHost host, IFilePicker picker) : IFilePicker
    {
        public IFilePicker Of => picker;

        public string? Open(string filter, string? folder) => Pick(() => picker.Open(filter, folder));

        public string? Save(string filter, int filterIndex, string folder, string name) => Pick(() => picker.Save(filter, filterIndex, folder, name));

        private string? Pick(Func<string?> pick)
        {
            var was = host.IsPicking;
            host.IsPicking = true;
            try
            {
                return pick();
            }
            finally
            {
                host.IsPicking = was;
            }
        }
    }

    /// <summary>Knows wrong words; tests put one of their own here.</summary>
    public ISpelling Spelling
    {
        get;
        set
        {
            field = value;
            Words?.Forget();
        }
    }

    /// <summary>Asks it on a thread of its own, for the lines under wrong words.</summary>
    public SpellWatch Words { get; }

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
        if (GoesOn)
        {
            try
            {
                using var before = System.Diagnostics.Process.GetProcessById(_after);
                before.WaitForExit(20_000);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // It has ended already.
            }
        }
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
        _look.Stop();
        _pipe?.Cancel();
        _instance?.Dispose();
        Words.Dispose();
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
        if (host.StartsAnew && LostPicture.IsMeantBy(e))
        {
            host.StartAnewSoon();
            return;
        }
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

    // ---- When nothing can be drawn any more ----

    /// <summary>On the command line of the copy that goes on: the process it waits for, and how often in a row this has happened.</summary>
    private const string After = "--after", Times = "--times";

    private const int MostTimes = 2;

    private readonly int _after;

    private readonly int _times;

    private bool _isEnding;

    private readonly System.Windows.Threading.DispatcherTimer _look = new() { Interval = TimeSpan.FromSeconds(5) };

    private static int NumberAt(string[] args, string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length && int.TryParse(args[i + 1], out var n) ? Math.Max(0, n) : 0;

    /// <summary>False while the program tries itself out: there it is to be told as a failure.</summary>
    public bool StartsAnew { get; set; } = true;

    /// <summary>When whatever is being done just now has come to its end: a step that is half done cannot be put by.</summary>
    private void StartAnewSoon()
    {
        if (!_isEnding)
        {
            _isEnding = true;
            _app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, StartAnew);
            _watch = new Timer(_ => GiveUpWaiting(), null, StuckAfter, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// The thread of the windows may be stuck for good in what cannot be drawn any more, and never comes to putting the work by. Then there is what the automatic copies hold; waiting for the user to end a dead window by
    /// himself would leave no more than that.
    /// </summary>
    private void GiveUpWaiting()
    {
        if (_hasBegun)
        {
            return;
        }
        Log("the windows do not answer any more");
        string[] files = [];
        try
        {
            files = [.. Windows.ToList().Select(w => w.ViewModel).Where(w => w.Document is { History.IsDirty: false }).Select(w => w.FilePath).OfType<string>()];
        }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException)
        {
            Log(e.ToString());
        }
        if (Launch(files))
        {
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }
    }

    private static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(20);

    private Timer? _watch;

    private volatile bool _hasBegun;

    private void LookAtPicture()
    {
        if (StartsAnew && !_isEnding && Windows.Any(w => w.IsVisible && w.WindowState != WindowState.Minimized) && LostPicture.IsDrawn() == false)
        {
            Log("nothing is drawn any more");
            StartAnewSoon();
        }
    }

    /// <summary>
    /// The windows cannot be drawn any more (<see cref="LostPicture"/>), so nobody could save or even close them: the work is put by, and the program starts once more and brings everything back.
    /// </summary>
    private void StartAnew()
    {
        _hasBegun = true;
        // Boxes of Windows are not drawn by the thread that has given up.
        while (!PutBy() && !Paths.IsTestMode && MessageBox.Show(Loc.Get("Restart_NotKept"), Loc.Get("App_Name"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
        {
        }
        string[] files = [.. Windows.Select(w => w.ViewModel).Where(w => w.Document is { History.IsDirty: false }).Select(w => w.FilePath).OfType<string>()];
        Dispose();
        if (Launch(files))
        {
            Environment.Exit(1);
        }
        if (!Paths.IsTestMode)
        {
            MessageBox.Show(Loc.Get("Restart_Again"), Loc.Get("App_Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Environment.Exit(1);
    }

    /// <summary>Starts the copy that goes on; false when it has happened too often, or cannot be done.</summary>
    private bool Launch(string[] files)
    {
        var times = DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime < TimeSpan.FromMinutes(5) ? _times + 1 : 1;
        if (times <= MostTimes)
        {
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                foreach (var a in (string[])[After, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), Times, times.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    .. Paths.IsTestMode ? (string[])["--data-dir", Paths.DataDir] : [], .. files])
                {
                    start.ArgumentList.Add(a);
                }
                using var next = System.Diagnostics.Process.Start(start);
                if (next is not null)
                {
                    AllowSetForegroundWindow(next.Id);
                    Log($"started again: {next.Id}");
                    return true;
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                Log(e.ToString());
            }
        }
        return false;
    }

    /// <summary>The program was started by <see cref="StartAnew"/>, and shows again what was open, saved or not.</summary>
    public bool GoesOn => _after > 0;

    public async Task GoOnAsync()
    {
        var first = NewWindow();
        foreach (var f in Arguments)
        {
            await first.ViewModel.OpenAsync(f);
        }
        // Lost once more before everything was back, some of it still belongs to the copy before that one.
        var kept = Recovery.Find().Where(w => w.Process == _after || _times > 1).Reverse().ToList();
        foreach (var work in kept)
        {
            await first.ViewModel.RecoverAsync(work);
        }
        var last = Windows.Count > 0 ? Windows[^1] : NewWindow();
        last.BringForward();
        await last.ViewModel.TellAsync(Loc.Get("Restart_Title"), Loc.Get(Recovery.Find().Count > 0 ? "Restart_Waiting" : kept.Count > 0 ? "Restart_Text" : "Restart_Nothing"));
    }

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
