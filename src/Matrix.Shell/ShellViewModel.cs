// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Common.Files;

namespace Matrix.Shell;

/// <summary>One answer to a question (a big button).</summary>
public sealed record DialogChoice(string Text, ICommand Command);

/// <summary>A question asked by something that goes on afterwards: with room for an answer in words, and always with a way to stop it.</summary>
/// <param name="Title">What it is about.</param>
/// <param name="Text">The question.</param>
/// <param name="Choices">The answers.</param>
/// <param name="Close">What Esc stands for; null when one of the answers has to be chosen.</param>
/// <param name="Stop">Puts an end to what has asked.</param>
public sealed record DialogQuestion(string Title, string Text, IReadOnlyList<string> Choices, string? Close, string? Stop)
{
    /// <summary>What stands in the field at first; null when nothing is to be typed.</summary>
    public string? Field { get; init; }

    /// <summary>What was wrong with the last answer.</summary>
    public string? Wrong { get; init; }

    /// <summary>The answer the keyboard starts on; -1 for the one that closes the question.</summary>
    public int Usual { get; init; }

    /// <summary>What is typed is a password: it is not shown unless the user wants to see it.</summary>
    public bool IsSecret { get; init; }

    /// <summary>Without what is in the field, which may be a password.</summary>
    public override string ToString() => Title;
}

/// <summary>A question or message inside the window (no separate Windows dialog box) with big buttons.</summary>
public sealed class DialogViewModel : ObservableObject
{
    /// <summary>The answer when what has asked is to be stopped.</summary>
    public const int Stopped = -2;

    private readonly TaskCompletionSource<int> _done = new();

    public DialogViewModel(DialogQuestion q) : this(q.Title, q.Text, q.Choices, q.Close)
    {
        (Field, HasField, HasSecret, Wrong, StopText, Usual) = (q.Field ?? "", q.Field is not null && !q.IsSecret, q.IsSecret, q.Wrong, q.Stop, q.Usual);
        StopCommand = new RelayCommand(() => _done.TrySetResult(Stopped));
    }

    public DialogViewModel(string title, string text, IReadOnlyList<string> choices, string? closeText)
    {
        Title = title;
        Text = text;
        CloseText = closeText;
        CloseCommand = new RelayCommand(() =>
        {
            // The key for it may be pressed at any time.
            if (CanClose)
            {
                _done.TrySetResult(-1);
            }
        }, () => CanClose);
        Choices = choices.Select((c, i) => new DialogChoice(c, new RelayCommand(() => _done.TrySetResult(i)))).ToList();
    }

    public string Title { get; }

    public string Text { get; }

    public IReadOnlyList<DialogChoice> Choices { get; }

    public string? CloseText { get; }

    /// <summary>It can be closed without choosing an answer.</summary>
    public bool CanClose => CloseText is not null;

    public ICommand CloseCommand { get; }

    /// <summary>What the user types.</summary>
    public string Field { get; set; } = "";

    public bool HasField { get; }

    /// <summary>The field is one for a password.</summary>
    public bool HasSecret { get; }

    public string? Wrong { get; }

    public string? StopText { get; }

    public ICommand? StopCommand { get; }

    public int Usual { get; }

    /// <summary>The number of the chosen answer, or -1 when the question was closed.</summary>
    public Task<int> Answer => _done.Task;
}

/// <summary>A page that takes the place of the document for a while (settings, printing…).</summary>
public interface IPage
{
    string Title { get; }

    /// <summary>The user goes back.</summary>
    void Leave();

    /// <summary>Asked before the user goes back; false when something on the page has to be put right first, and the page says what.</summary>
    bool MayLeave() => true;

    /// <summary>Escape was pressed; true when that has ended something on the page, so that it does not lead back.</summary>
    bool Escape() => false;
}

/// <summary>Something that lies over the document and has to be dealt with first, like a question, but with contents of its own: a window of a macro.</summary>
public interface ICover
{
    /// <summary>A key was pressed, wherever the keyboard is; what is marked as handled goes no further.</summary>
    void OnKey(KeyEventArgs e);

    /// <summary>The user wants to close the window of the program.</summary>
    void AskToClose();
}

/// <summary>One window: the document in it, the page shown, questions and short messages.</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly Stack<object> _pages = new();
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly DispatcherTimer _recoveryTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private DialogViewModel? _dialog;
    private string? _toast;

    /// <summary>The window covers the whole screen, without the bars of Windows and the buttons above the document. A button that is always there leads back, and Esc does.</summary>
    public bool IsFullScreen
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }
            if (value)
            {
                ShowToast(Loc.Get("Full_Hint"));
            }
            else if (Toast == Loc.Get("Full_Hint"))
            {
                Toast = null;
            }
        }
    }

    public ICommand FullScreenCommand { get; }

    public ShellViewModel(ShellHost host)
    {
        Host = host;
        RelayCommand.MadeFor(this);
        FullScreenCommand = new RelayCommand(() => IsFullScreen = !IsFullScreen, () => IsFullScreen || IsDocumentShown);
        BackCommand = new RelayCommand(Back, () => CanGoBack && !HasDialog && !IsBusy && !IsCovered);
        MenuCommand = new RelayCommand(() => Show(new MenuViewModel(this)), () => Document is not null && IsDocumentShown && !IsCovered && !IsBusy);
        SettingsCommand = new RelayCommand(() => Show(new SettingsViewModel(this)));
        AboutCommand = new RelayCommand(() => Show(new AboutViewModel(this)));
        HelpCommand = new RelayCommand(what => Show(new Help.HelpPage(what as string ?? Help.HelpPage.Manual)), _ => !IsHelpShown && !HasDialog && !IsBusy && !IsCovered);
        NewFromCommand = new AsyncCommand(t => NewFromAsync((TemplateTile)t!));
        NewCommand = new AsyncCommand(m => NewAsync(m as IDocumentModule ?? Host.Modules[0]));
        OpenCommand = new AsyncCommand(_ => OpenAsync(null));
        OpenPathCommand = new AsyncCommand(p => OpenAsync((string)p!));
        SaveCommand = new AsyncCommand(_ => SaveAsync(), _ => Document is not null && !IsCovered && !IsBusy);
        SaveAsCommand = new AsyncCommand(_ => SaveAsAsync(), _ => Document is not null && !IsCovered && !IsBusy);
        PrintCommand = new AsyncCommand(what => PrintAsync(what is "pdf"), _ => Document is not null && !IsCovered && !IsBusy);
        PasswordCommand = new RelayCommand(() => Show(new PasswordViewModel(this)), () => Document is not null);
        UndoCommand = new RelayCommand(() => Step(false), () => !IsBusy && Document is { History.CanUndo: true } && IsDocumentShown && !IsCovered);
        RedoCommand = new RelayCommand(() => Step(true), () => !IsBusy && Document is { History.CanRedo: true } && IsDocumentShown && !IsCovered);
        _toastTimer.Tick += (_, _) => Toast = null;
        _recoveryTimer.Tick += (_, _) => KeepForRecovery(force: false);
        _busyTimer.Tick += (_, _) => TellTime();
        _recoveryTimer.Start();
        Loc.Instance.PropertyChanged += OnLanguageChanged;
        _pages.Push(new MenuViewModel(this));
    }

    public ShellHost Host { get; }

    public ICommand BackCommand { get; }

    public ICommand MenuCommand { get; }

    public ICommand SettingsCommand { get; }

    public ICommand AboutCommand { get; }

    /// <summary>The manual; with the name of one of the notices, that one.</summary>
    public ICommand HelpCommand { get; }

    public ICommand NewCommand { get; }

    public ICommand OpenCommand { get; }

    public ICommand OpenPathCommand { get; }

    public ICommand SaveCommand { get; }

    public ICommand SaveAsCommand { get; }

    public ICommand PrintCommand { get; }

    /// <summary>The page where the document gets a password, or loses it.</summary>
    public ICommand PasswordCommand { get; }

    /// <summary>A new document from a template.</summary>
    public ICommand NewFromCommand { get; }

    public ICommand UndoCommand { get; }

    public ICommand RedoCommand { get; }

    /// <summary>The view closes its window.</summary>
    public Action? CloseWindow { get; set; }

    // ---- Pages ----

    public object Page => _pages.Peek();

    public bool CanGoBack => _pages.Count > 1;

    public bool IsDocumentShown => Document is not null && ReferenceEquals(Page, Document.View);

    public bool IsMenuShown => Page is MenuViewModel;

    public bool IsHelpShown => Page is Help.HelpPage;

    public string Title => Page switch
    {
        _ when IsDocumentShown => DocumentTitle,
        IPage p => p.Title,
        _ => Loc.Get("App_Name"),
    };

    public string WindowTitle => Document is null ? Loc.Get("App_Name") : $"{DocumentTitle} – {Loc.Get("App_Name")}";

    public void Show(object page)
    {
        // What was said about the page before it would only lie over this one.
        Toast = null;
        _pages.Push(page);
        PageChanged();
    }

    public void Back()
    {
        if (_pages.Count > 1 && (Page as IPage)?.MayLeave() != false)
        {
            (_pages.Pop() as IPage)?.Leave();
            PageChanged();
        }
    }

    /// <summary>Back to the document, or to the start page when there is none.</summary>
    public void Home()
    {
        while (_pages.Count > 1)
        {
            (_pages.Pop() as IPage)?.Leave();
        }
        PageChanged();
    }

    private void PageChanged()
    {
        RaiseAll();
        if (IsDocumentShown)
        {
            Document!.Activate();
        }
        PageShown?.Invoke();
    }

    public event Action? PageShown;

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Item[]")
        {
            RaiseAll();
        }
    }

    // ---- Questions, messages, waiting ----

    public DialogViewModel? Dialog
    {
        get => _dialog;
        private set
        {
            if (Set(ref _dialog, value))
            {
                Raise(nameof(HasDialog));
            }
        }
    }

    public bool HasDialog => _dialog is not null;

    public Task<int> AskAsync(string title, string text, IReadOnlyList<string> choices, string? close = null) => AskAsync(new DialogViewModel(title, text, choices, close ?? Loc.Get("Common_Cancel")));

    /// <summary>Asks for something that goes on afterwards: the number of the answer (or <see cref="DialogViewModel.Stopped"/>), and what was typed.</summary>
    public async Task<(int Answer, string Text)> AskAsync(DialogQuestion question)
    {
        var d = new DialogViewModel(question);
        var answer = await AskAsync(d);
        return (answer, d.Field);
    }

    private async Task<int> AskAsync(DialogViewModel d)
    {
        while (Dialog is { } before)
        {
            await before.Answer;
            await Task.Yield();
        }
        Dialog = d;
        var answer = await d.Answer;
        Dialog = null;
        if (IsDocumentShown && !IsCovered)
        {
            Document!.Activate();
        }
        return answer;
    }

    /// <summary>What lies over the document; null when nothing does. Questions lie over it, too.</summary>
    public ICover? Cover
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(IsCovered));
                CommandManager.InvalidateRequerySuggested();
                if (value is null && IsDocumentShown && !HasDialog)
                {
                    Document!.Activate();
                }
            }
        }
    }

    public bool IsCovered => Cover is not null;

    public Task TellAsync(string title, string text) => AskAsync(title, text, [], Loc.Get("Common_Ok"));

    public string? Toast
    {
        get => _toast;
        private set => Set(ref _toast, value);
    }

    public void ShowToast(string text)
    {
        if (IsAside)
        {
            OnScreen(() => ShowToast(text));
            return;
        }
        Toast = text;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(text.Length / 11.0, 4, 14));
        _toastTimer.Start();
    }

    /// <summary>What is said there is no longer true.</summary>
    public void TakeBackToast(string text)
    {
        if (Toast == text)
        {
            _toastTimer.Stop();
            Toast = null;
        }
    }

    // ---- Undo ----

    /// <summary>
    /// Finishes typing in progress. When that cannot be done, the user has to see why: with another page in front (the menu, the
    /// help) the one with the wrong entry comes forward, or nothing would seem to happen.
    /// </summary>
    private bool Finished(IDocument d)
    {
        if (d.EndEditing())
        {
            return true;
        }
        if (!IsDocumentShown)
        {
            var isMoved = false;
            while (_pages.Count > 1 && !IsDocumentShown && (Page as IPage)?.MayLeave() != false)
            {
                (_pages.Pop() as IPage)?.Leave();
                isMoved = true;
            }
            if (isMoved)
            {
                PageChanged();
                ShowToast(Loc.Get("Finish_First"));
            }
        }
        return false;
    }

    private void Step(bool forward)
    {
        if (IsBusy || Document is not { } d || !Finished(d))
        {
            return;
        }
        if (d.BeforeStep(forward) && d.Step(forward) is { } step)
        {
            d.ShowPlace(step);
        }
    }

    public string UndoHint => Document?.History is { CanUndo: true, UndoName: { } n } ? Loc.F("Undo_Hint", Loc.Get(n)) : Loc.Get("Common_Undo");

    public string RedoHint => Document?.History is { CanRedo: true, RedoName: { } n } ? Loc.F("Redo_Hint", Loc.Get(n)) : Loc.Get("Common_Redo");

    /// <summary>Finishes typing, and whatever it has set off; false when that cannot be done, or the document is another one by then.</summary>
    private async Task<bool> SettledAsync(IDocument d)
    {
        if (!Finished(d))
        {
            return false;
        }
        await d.SettleAsync();
        return Document == d && !IsBusy && Finished(d);
    }

    // ---- What has to wait ----

    private int _commands;
    private (Task Until, Func<bool>? Is, Action? Not)? _putOff;

    /// <summary>
    /// Something has to come to its end before a command can do what it is about to do: it is broken off now, and begun anew by itself afterwards. False when no command of this window is
    /// being carried out; then somebody else has to see to it.
    /// </summary>
    /// <param name="until">What comes first.</param>
    /// <param name="isStillMeant">Whether the command would do the same as before; null when it always does.</param>
    /// <param name="otherwise">Done in its place when it would not.</param>
    public bool PutOff(Task until, Func<bool>? isStillMeant = null, Action? otherwise = null)
    {
        if (_commands == 0)
        {
            return false;
        }
        _putOff = (until, isStillMeant, otherwise);
        return true;
    }

    internal void Carry(Action command)
    {
        _commands++;
        try
        {
            command();
        }
        finally
        {
            _commands--;
        }
        if (_commands == 0 && _putOff is { } put)
        {
            _putOff = null;
            ShellHost.Watch(AgainAsync(put.Until, command, put.Is, put.Not));
        }
    }

    private async Task AgainAsync(Task until, Action command, Func<bool>? isStillMeant, Action? otherwise)
    {
        var d = Document;
        // Whoever has begun it is told when it fails.
        await Task.WhenAny(until);
        for (var i = 0; i < 400 && Document == d && (IsBusy || IsAway); i++)
        {
            // Something else has come in between, a file that is being checked, say: it is over in a moment.
            await Task.Delay(25);
        }
        if (Document == d && !IsBusy && !HasDialog && !IsCovered)
        {
            if (isStillMeant?.Invoke() == false)
            {
                otherwise?.Invoke();
                return;
            }
            Carry(command);
        }
    }

    private async Task PrintAsync(bool pdf)
    {
        if (!IsBusy && Document is { } d && await SettledAsync(d))
        {
            if (!IsDocumentShown)
            {
                Home();
            }
            d.ShowPrintPage(pdf);
        }
    }

    /// <summary>"agreed" is false when Windows closed the window while shutting down: nobody could be asked about unsaved work.</summary>
    public void WindowClosed(bool agreed)
    {
        _recoveryTimer.Stop();
        _toastTimer.Stop();
        _busyTimer.Stop();
        Loc.Instance.PropertyChanged -= OnLanguageChanged;
        while (_pages.Count > 1)
        {
            // Their clocks would go on, and hold the document in memory as long as the program runs.
            (_pages.Pop() as IPage)?.Leave();
        }
        CloseDocument(keepWork: !agreed);
    }

    // ---- For keeping copies while the user is not typing ----

    public DateTime LastInput { get; set; }

    /// <summary>A recovery copy being made in the background.</summary>
    private sealed class CopyWork(IDocument document)
    {
        public readonly IDocument Document = document;
        public readonly CancellationTokenSource Stop = new();

        /// <summary>From here on the document is not looked at any more.</summary>
        public readonly ManualResetEventSlim HasRead = new();
        public Task All = Task.CompletedTask;
    }

    private CopyWork? _copy;

    /// <summary>How often in a row the user went on working before a copy was ready.</summary>
    private int _copiesStopped;

    private const int MostStopped = 3;

    /// <summary>
    /// Makes a recovery copy when there is unsaved work newer than the last one. "force": now, and it is there when this returns;
    /// otherwise when the user pauses, and in the background, because a long list takes seconds.
    /// </summary>
    public void KeepForRecovery(bool force)
    {
        var pause = Math.Max(Host.Settings.Current.RecoverySeconds, _recoveryCost.TotalSeconds * 20);
        if (force || _copy is null && DateTime.UtcNow - _lastRecovery >= TimeSpan.FromSeconds(pause) && DateTime.UtcNow - LastInput >= TimeSpan.FromSeconds(2))
        {
            Keep(aside: !force);
        }
    }

    /// <summary>Nothing would be lost if the program ended now: all is saved, or there is a copy of how it is.</summary>
    public bool IsKept => Document is not { History: { IsDirty: true } history } || history.Position == _recoveredPosition;

    /// <summary>A copy at once, while the window says so: a long list takes seconds. It is there when this is done.</summary>
    private async Task KeepNowAsync()
    {
        if (Document is not { } d || IsBusy || !d.History.IsDirty || d.History.IsRunning || d.History.Position == _recoveredPosition)
        {
            return;
        }
        EndCopy();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var position = d.History.Position;
        try
        {
            await WhileBusyAsync(Loc.Get("Busy_Keeping"), () =>
            {
                var (extension, content) = d.RecoveryCopy(CancellationToken.None);
                var password = _password ?? _passwordOnDisk;
                var bytes = content();
                Host.Recovery.Save(_recoveryId, extension, password is null ? bytes : ProtectedFile.Make(bytes, password), FilePath, DocumentName);
                return true;
            });
            _recoveredPosition = position;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ShellHost.Log("recovery copy: " + e);
        }
        _lastRecovery = DateTime.UtcNow;
        _recoveryCost = clock.Elapsed;
    }

    /// <param name="aside">In the background; otherwise the copy is there when this returns.</param>
    public void Keep(bool aside)
    {
        if (Document is not { } d || IsAway || !d.History.IsDirty || d.History.IsRunning || IsBusy && aside || d.History.Position == _recoveredPosition)
        {
            return;
        }
        EndCopy();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var position = d.History.Position;
        var work = new CopyWork(d);
        try
        {
            var (extension, content) = d.RecoveryCopy(work.Stop.Token);
            var (id, path, name) = (_recoveryId, FilePath, DocumentName);
            // A copy is never less protected than the file, also when the password is to go but has not been saved away yet.
            var password = _password ?? _passwordOnDisk;
            byte[] Closed(byte[] bytes) => password is null ? bytes : ProtectedFile.Make(bytes, password);
            if (aside)
            {
                work.All = Task.Run(() =>
                {
                    byte[] bytes;
                    try
                    {
                        bytes = content();
                    }
                    finally
                    {
                        work.HasRead.Set();
                    }
                    Host.Recovery.Save(id, extension, Closed(bytes), path, name);
                });
                _copy = work;
                d.History.Changing += LetGo;
                _ = FinishCopyAsync(work, position, clock);
                return;
            }
            Host.Recovery.Save(id, extension, Closed(content()), path, name);
            _recoveredPosition = position;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Whatever is wrong, the user goes on working, or is asked where else to save.
            ShellHost.Log("recovery copy: " + e);
        }
        _lastRecovery = DateTime.UtcNow;
        _recoveryCost = clock.Elapsed;
    }

    private async Task FinishCopyAsync(CopyWork work, long position, System.Diagnostics.Stopwatch clock)
    {
        try
        {
            await work.All;
            if (_copy == work)
            {
                _recoveredPosition = position;
                _copiesStopped = 0;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            ShellHost.Log("recovery copy: " + e);
        }
        if (_copy == work)
        {
            Forget(work);
            _lastRecovery = DateTime.UtcNow;
            _recoveryCost = work.Stop.IsCancellationRequested ? _recoveryCost : clock.Elapsed;
        }
    }

    private void Forget(CopyWork work)
    {
        work.Document.History.Changing -= LetGo;
        _copy = null;
    }

    /// <summary>
    /// The document is about to change while a copy of it is being made: the copy is dropped and made again later. When that has
    /// happened several times in a row, the change waits for it instead, or there would never be one.
    /// </summary>
    private void LetGo()
    {
        if (_copy is { } work && !work.HasRead.IsSet)
        {
            if (_copiesStopped < MostStopped)
            {
                _copiesStopped++;
                work.Stop.Cancel();
            }
            work.HasRead.Wait();
        }
    }

    /// <summary>Brings a copy that is being made to an end, so that nothing comes after what is done next with the copies.</summary>
    private void EndCopy()
    {
        if (_copy is not { } work)
        {
            return;
        }
        work.Stop.Cancel();
        ((IAsyncResult)work.All).AsyncWaitHandle.WaitOne();
        Forget(work);
    }
}
