// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Files;

namespace Matrix.Shell;

/// <summary>Opening and saving, the same for every kind of document.</summary>
public sealed partial class ShellViewModel
{
    private string _recoveryId = RecoveryStore.NewId();
    private long _recoveredPosition = -1;
    private DateTime _lastRecovery = DateTime.UtcNow;
    private TimeSpan _recoveryCost;
    private FileStamp? _stamp;
    private bool _originalKept;
    /// <summary>What the user has agreed to for a file: the same is not asked again, but what comes up later is.</summary>
    private readonly HashSet<(string Path, string Title, string Text)> _agreed = [];

    /// <summary>What the document is saved with. It is held in memory only: never in the settings, a log or a message.</summary>
    private string? _password;

    /// <summary>What the file on the disk asks for now; another one than <see cref="_password"/> until the document is saved.</summary>
    private string? _passwordOnDisk;

    /// <summary>The document is saved with a password.</summary>
    public bool IsProtected => _password is not null;

    /// <summary>The password has been changed since the document was saved.</summary>
    public bool IsPasswordNew => _password != _passwordOnDisk;

    public IDocument? Document { get; private set; }

    /// <summary>Null until the document has been saved for the first time.</summary>
    public string? FilePath { get; private set; }

    private string DocumentName => FilePath is { } p ? Path.GetFileNameWithoutExtension(p) : Document?.SuggestedName ?? "";

    private string DocumentTitle => (FilePath is { } p ? Path.GetFileName(p) : Document?.SuggestedName ?? "") + (Document?.History.IsDirty == true ? " •" : "");

    public bool IsDirty => Document?.History.IsDirty == true;

    private void SetDocument(IDocument? document, string? path, FileStamp? stamp, string? password = null)
    {
        CloseDocument();
        Document = document;
        _password = _passwordOnDisk = password;
        FilePath = path;
        _stamp = stamp;
        _originalKept = false;
        _recoveredPosition = -1;
        _recoveryId = RecoveryStore.NewId();
        _agreed.Clear();
        while (_pages.Count > 0)
        {
            (_pages.Pop() as IPage)?.Leave();
        }
        _pages.Push(document is null ? new MenuViewModel(this) : document.View);
        if (document is not null)
        {
            document.History.Changed += OnHistoryChanged;
        }
        PageChanged();
    }

    private void OnHistoryChanged(Common.Editing.Step _) => StateChanged();

    private void StateChanged()
    {
        if (IsAside)
        {
            _stateIsNew = true;
            return;
        }
        Raise(nameof(Title));
        Raise(nameof(WindowTitle));
        Raise(nameof(UndoHint));
        Raise(nameof(RedoHint));
        Raise(nameof(IsDirty));
    }

    private void CloseDocument(bool keepWork = false)
    {
        if (Document is { } old)
        {
            EndCopy();
            old.History.Changed -= OnHistoryChanged;
            if (keepWork && old.History.IsDirty)
            {
                // It is offered again at the next start.
                KeepForRecovery(force: true);
            }
            else
            {
                Host.Recovery.Remove(_recoveryId);
            }
            old.Closed();
            Document = null;
            FilePath = null;
            _password = _passwordOnDisk = null;
        }
    }

    /// <summary>The window another document goes into: this one when it is free, otherwise a new one.</summary>
    private ShellViewModel Target()
    {
        // What is still being typed belongs to the document: with it, the document is not a blank one any more.
        var isFree = Document is not { } d || FilePath is null && d.EndEditing() && d.IsBlank;
        return isFree ? this : Host.NewWindow().ViewModel;
    }

    public Task NewAsync(IDocumentModule module)
    {
        var target = Target();
        target.SetDocument(module.Create(target, null, null), null, null);
        return Task.CompletedTask;
    }

    public async Task NewFromAsync(TemplateTile tile)
    {
        var loaded = await WhileBusyAsync(Loc.F("Open_Busy", tile.Name), () => tile.Module.LoadTemplate(tile.Template));
        var target = Target();
        target.SetDocument(tile.Module.Create(target, loaded, null), null, null);
        if (target != this && CanGoBack)
        {
            Back();
        }
    }

    private string OpenFilter
    {
        get
        {
            static string Stars(IEnumerable<string> extensions) => string.Join(';', extensions.Select(e => "*" + e));
            return $"{Loc.Get("Files_All")}|{Stars(Host.Modules.SelectMany(m => m.Extensions))}|{Loc.Get("Files_Any")}|*.*";
        }
    }

    public async Task OpenAsync(string? path)
    {
        path ??= Host.Picker.Open(OpenFilter, FilePath is { } own ? Path.GetDirectoryName(own) : null);
        if (path is null)
        {
            return;
        }
        path = Path.GetFullPath(path);
        if (Host.FindWindow(path) is { } open)
        {
            Back();
            open.BringForward();
            return;
        }
        if (Host.Modules.FirstOrDefault(m => m.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant())) is not { } module)
        {
            await TellAsync(Loc.Get("Open_Failed"), Loc.F("Open_NotKnown", Path.GetFileName(path)));
            return;
        }
        if (await LoadAsync(module, path, path) is not { } loaded)
        {
            return;
        }
        if (CanGoBack)
        {
            Back();
        }
        var target = Target();
        target.SetDocument(module.Create(target, loaded.Content, path), path, loaded.Stamp, loaded.Password);
        Host.Settings.AddRecent(path);
    }

    /// <summary>A file that has been read. Not a record: those write out all they hold when they are made a text of.</summary>
    private sealed class Loaded(object content, FileStamp stamp, string? password)
    {
        public object Content { get; } = content;

        public FileStamp Stamp { get; } = stamp;

        public string? Password { get; } = password;
    }

    private async Task<Loaded?> LoadAsync(IDocumentModule module, string file, string name)
    {
        try
        {
            var busy = Loc.F("Open_Busy", Path.GetFileName(name));
            var (stamp, content, closed) = await WhileBusyAsync(() => busy, () =>
            {
                var bytes = SafeFile.ReadAll(file);
                // By the file itself: a recovery copy may be of another kind than the document it was made of.
                return ProtectedFile.IsOne(bytes) ? (FileStamp.Of(file, bytes), (object?)null, ProtectedFile.Read(bytes)) : (FileStamp.Of(file, bytes), module.Load(file, bytes), null);
            }, abandon: true);
            if (closed is null)
            {
                return new Loaded(content!, stamp, null);
            }
            if (await UnlockAsync(closed, busy, Path.GetFileName(name)) is not { } open)
            {
                return null;
            }
            return new Loaded(await WhileBusyAsync(() => busy, () => module.Load(file, open.Content), abandon: true), stamp, open.Password);
        }
        catch (Common.Editing.CalledOffException)
        {
            ShowToast(Loc.F("Open_CalledOff", Path.GetFileName(name)));
        }
        catch (FileOpenException e)
        {
            // The name promised a kind of file that is known here, so what is inside is what is wrong.
            var problem = e.Problem == OpenProblem.NotKnown ? OpenProblem.Damaged : e.Problem;
            await TellAsync(Loc.Get("Open_Failed"), Loc.F("Open_" + problem, Path.GetFileName(name)));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            Host.Settings.Update(s => s.RecentFiles.RemoveAll(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase)));
            (Page as MenuViewModel)?.Refresh();
            await TellAsync(Loc.Get("Open_Failed"), Loc.F("Open_Missing", name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await TellAsync(Loc.Get("Open_Failed"), Loc.F("Open_NoAccess", Path.GetFileName(name)));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ShellHost.Log(e.ToString());
            await TellAsync(Loc.Get("Open_Failed"), Loc.F("Open_Damaged", Path.GetFileName(name)));
        }
        return null;
    }

    /// <summary>Asks for the password until it is right; null when the user gives up. Without a password when nobody has chosen one for the file.</summary>
    private async Task<(byte[] Content, string? Password)?> UnlockAsync(ProtectedFile file, string busy, string name)
    {
        if (await WhileBusyAsync(busy, () => file.OpenWithout()) is { } free)
        {
            return (free, null);
        }
        var typed = "";
        string? wrong = null;
        while (true)
        {
            (var answer, typed) = await AskAsync(new DialogQuestion(Loc.Get("Password_AskTitle"), Loc.F("Password_AskText", name), [Loc.Get("Menu_Open")], Loc.Get("Common_Cancel"), null) { Field = typed, IsSecret = true, Wrong = wrong });
            if (answer != 0)
            {
                return null;
            }
            if (typed.Length == 0)
            {
                wrong = Loc.Get("Password_Empty");
                continue;
            }
            try
            {
                var password = typed;
                if (await WhileBusyAsync(Loc.Get("Password_Checking"), file.IsSlow, stop => file.Open(password, stop)) is { } content)
                {
                    return (content, password);
                }
                wrong = Loc.Get("Password_Wrong");
            }
            catch (OperationCanceledException)
            {
                wrong = null;
            }
        }
    }

    /// <summary>
    /// Gives the document a password, another one, or none any more, and saves it: a password that is only meant protects nothing.
    /// </summary>
    public async Task SetPasswordAsync(string? password)
    {
        if (Document is not { } d)
        {
            return;
        }
        EndCopy();
        _password = password;
        // What was agreed to before was said about a document without a password.
        _agreed.Clear();
        d.History.MarkDirty();
        // The recovery copy that is there may be one without a password.
        Host.Recovery.Remove(_recoveryId);
        _recoveredPosition = -1;
        Home();
        StateChanged();
        if (!await SaveAsync())
        {
            await KeepNowAsync();
            ShowToast(Loc.Get(password is null ? "Password_LaterOff" : "Password_Later"));
        }
    }

    /// <summary>Opens work left over from a crash. It stays "unsaved", and its copy is kept until it is saved or thrown away.</summary>
    public async Task RecoverAsync(RecoveredWork work)
    {
        if (Host.Modules.FirstOrDefault(m => m.Extensions.Contains(Path.GetExtension(work.File).ToLowerInvariant())) is not { } module
            || await LoadAsync(module, work.File, work.OriginalPath ?? work.Title + Path.GetExtension(work.File)) is not { } loaded)
        {
            return;
        }
        var target = Target();
        var original = work.OriginalPath is { } p && File.Exists(p) ? p : null;
        target.SetDocument(module.Create(target, loaded.Content, original ?? work.Title + Path.GetExtension(work.File)), original, null, loaded.Password);
        target.Document!.History.MarkDirty();
        target._recoveryId = work.Id;
        await target.KeepNowAsync();
        target.StateChanged();
        target.ShowToast(Loc.Get("Recovery_Opened"));
    }

    // ---- Saving ----

    public async Task<bool> SaveAsync()
    {
        if (IsBusy || Document is not { } d || !await SettledAsync(d))
        {
            return false;
        }
        if (FilePath is not { } path || !CanWrite(d, path))
        {
            return await SaveAsAsync();
        }
        switch (await AgreeAsync(d, path, isOwnFile: true))
        {
            case (Agreement.Safer, var other):
                return await SaveAsAsync(other ?? Path.GetExtension(path), asCopy: true);
            case (Agreement.No, _):
                return false;
        }
        if (File.Exists(path) && _stamp?.StillMatches(path) != true)
        {
            switch (await AskAsync(Loc.Get("Save_ChangedTitle"), Loc.F("Save_ChangedText", Path.GetFileName(path)), [Loc.Get("Save_AsCopy"), Loc.Get("Save_Overwrite")]))
            {
                case 0:
                    return await SaveAsAsync(Path.GetExtension(path), asCopy: true);
                case -1:
                    return false;
            }
        }
        return await WriteAsync(d, path);
    }

    private enum Agreement { Yes, Safer, No }

    /// <summary>Everything the user has to know before this file is written, one after the other. With the kind of file the safer way uses.</summary>
    private async Task<(Agreement, string? Safer)> AgreeAsync(IDocument d, string path, bool isOwnFile)
    {
        List<SaveConcern> all = [.. _password is not null && !CanProtect(d, path) ? (SaveConcern[])[NoPasswordThere(d, path)] : [], .. d.ConcernsAbout(path, isOwnFile)];
        foreach (var concern in all)
        {
            var known = (path.ToUpperInvariant(), concern.Title, concern.Text);
            if (_agreed.Contains(known))
            {
                continue;
            }
            switch (await AskAsync(concern.Title, concern.Text, concern.Safer is { } safer ? [safer, concern.GoOn] : [concern.GoOn]))
            {
                case 0 when concern.Safer is not null:
                    return (Agreement.Safer, concern.SaferExtension);
                case -1:
                    return (Agreement.No, null);
            }
            _agreed.Add(known);
        }
        return (Agreement.Yes, null);
    }

    private static bool CanProtect(IDocument d, string path) => d.Module.SaveTypes.Any(t => t.CanProtect && string.Equals(t.Extension, Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));

    private static SaveConcern NoPasswordThere(IDocument d, string path)
    {
        var better = d.Module.SaveTypes.FirstOrDefault(t => t.CanProtect);
        return new SaveConcern(Loc.Get("Password_LostTitle"), Loc.F("Password_LostText", Path.GetFileName(path)), Loc.Get("Password_LostGo"), better is null ? null : Loc.F("Password_LostSafer", better.Extension.TrimStart('.')), better?.Extension);
    }

    private static bool CanWrite(IDocument d, string path) => d.Module.SaveTypes.Any(t => string.Equals(t.Extension, Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));

    public async Task<bool> SaveAsAsync(string? extension = null, bool asCopy = false)
    {
        if (IsBusy || Document is not { } d || !await SettledAsync(d))
        {
            return false;
        }
        var types = d.Module.SaveTypes;
        extension ??= FilePath is { } own && CanWrite(d, own) ? Path.GetExtension(own).ToLowerInvariant() : types[0].Extension;
        var index = Math.Max(0, types.ToList().FindIndex(t => t.Extension == extension));
        var folder = FilePath is { } p ? Path.GetDirectoryName(p)! : Host.Paths.Documents;
        var name = asCopy ? Path.GetFileNameWithoutExtension(FreeCopyName(folder, extension)) : DocumentName;
        while (true)
        {
            var path = Host.Picker.Save(string.Join('|', types.Select(t => $"{Loc.Get(t.NameKey)} (*{t.Extension})|*{t.Extension}")), index + 1, folder, name + extension);
            if (path is null)
            {
                return false;
            }
            path = Path.GetFullPath(path);
            if (!CanWrite(d, path))
            {
                path += extension;
            }
            if (Host.FindWindow(path) is { } other && other.ViewModel != this)
            {
                await TellAsync(Loc.Get("Save_Failed"), Loc.F("Save_OpenElsewhere", Path.GetFileName(path)));
                continue;
            }
            switch (await AgreeAsync(d, path, isOwnFile: string.Equals(path, FilePath, StringComparison.OrdinalIgnoreCase)))
            {
                case (Agreement.Safer, var better):
                    extension = better ?? extension;
                    index = Math.Max(0, types.ToList().FindIndex(t => t.Extension == extension));
                    name = Path.GetFileNameWithoutExtension(path);
                    continue;
                case (Agreement.No, _):
                    return false;
            }
            if (!await WriteAsync(d, path))
            {
                return false;
            }
            return true;
        }
    }

    /// <summary>"Name (copy).xlsx", or with a number when that exists.</summary>
    private string FreeCopyName(string folder, string extension) => Common.Platform.AppPaths.FreeName(folder, Loc.F("Save_CopyName", DocumentName), extension);

    private async Task<bool> WriteAsync(IDocument d, string path)
    {
        if (d.History.IsRunning || IsCovered)
        {
            // A macro of another window has got hold of it while the file was being chosen: what it has done so far is nothing to keep.
            await TellAsync(Loc.Get("Save_Failed"), Loc.F("Save_InUseByMacro", Path.GetFileName(path)));
            return false;
        }
        string? problem;
        try
        {
            var isOwn = string.Equals(path, FilePath, StringComparison.OrdinalIgnoreCase);
            var keep = Host.Settings.Current.KeepOriginals && !(isOwn && _originalKept) && File.Exists(path);
            var password = CanProtect(d, path) ? _password : null;
            // What it is at, for the window to tell.
            var at = "Save_Busy";
            _stamp = await WhileBusyAsync(() => Loc.F(Volatile.Read(ref at), Path.GetFileName(path)), () =>
            {
                var bytes = d.Write(path);
                Volatile.Write(ref at, "Save_Checking");
                d.Verify(path, bytes);
                if (password is not null)
                {
                    var plain = bytes;
                    bytes = ProtectedFile.Make(plain, password);
                    if (ProtectedFile.Read(bytes).Open(password)?.AsSpan().SequenceEqual(plain) != true)
                    {
                        throw new SaveCheckException("the protected file does not open");
                    }
                }
                // Until here nothing has been touched on the disk. From here on it is carried through: the old file is replaced in one step.
                Common.Editing.StopSign.Shut();
                Volatile.Write(ref at, "Save_Busy");
                if (keep)
                {
                    SafeFile.KeepOriginal(path, Host.Paths.BackupDir, password: password);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                return SafeFile.Write(path, bytes, written => { if (!written.AsSpan().SequenceEqual(bytes)) { throw new SaveCheckException("the disk returned something else"); } });
            });
            FilePath = path;
            _originalKept = true;
            _passwordOnDisk = password;
            d.History.MarkSaved();
            d.Saved(path);
            EndCopy();
            Host.Recovery.Remove(_recoveryId);
            _recoveredPosition = -1;
            Host.Settings.AddRecent(path);
            StateChanged();
            ShowToast(Loc.F(password is null ? "Save_Done" : "Save_DoneProtected", Path.GetFileName(path)));
            return true;
        }
        catch (Common.Editing.CalledOffException)
        {
            // The document is as unsaved as it was before, and the file as old.
            ShowToast(Loc.F(File.Exists(path) ? "Save_CalledOff" : "Save_CalledOffNew", Path.GetFileName(path)));
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            problem = Loc.F("Save_NoAccess", Path.GetFileName(path));
        }
        catch (IOException e)
        {
            ShellHost.Log("save: " + e);
            // 0x70 and 0x27: the disk is full; 0x20 and 0x21: another program holds the file.
            problem = Loc.F((e.HResult & 0xFFFF) switch { 0x70 or 0x27 => "Save_DiskFull", 0x20 or 0x21 => "Save_InUse", _ => "Save_IoError" }, Path.GetFileName(path));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ShellHost.Log("save: " + e);
            problem = Loc.F("Save_CheckFailed", Path.GetFileName(path));
        }
        await KeepNowAsync();
        return await AskAsync(Loc.Get("Save_Failed"), problem, [Loc.Get("Save_Elsewhere")]) == 0 && await SaveAsAsync(Path.GetExtension(path).ToLowerInvariant(), asCopy: true);
    }

    /// <summary>Asks about unsaved work; false when the window has to stay open.</summary>
    public async Task<bool> MayCloseAsync()
    {
        if (IsBusy)
        {
            return false;
        }
        if (Document is not { } d)
        {
            return true;
        }
        if (!await SettledAsync(d))
        {
            return false;
        }
        d.Closing();
        if (!d.History.IsDirty)
        {
            return true;
        }
        var closes = await AskAsync(Loc.Get("Close_Title"), Loc.F("Close_Text", FilePath is { } p ? Path.GetFileName(p) : d.SuggestedName), [Loc.Get("Common_Save"), Loc.Get("Close_DontSave")]) switch
        {
            0 => await SaveAsync(),
            1 => true,
            _ => false,
        };
        if (!closes)
        {
            d.NotClosed();
        }
        return closes;
    }
}
