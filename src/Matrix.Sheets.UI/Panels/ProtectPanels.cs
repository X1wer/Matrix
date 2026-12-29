// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>What is allowed on a protected sheet, one line of the list.</summary>
public sealed class PermissionTick(Permissions may, bool on) : ObservableObject
{
    private bool _isOn = on;

    public Permissions May { get; } = may;

    public string Text => Loc.Get("May_" + May);

    public bool IsOn { get => _isOn; set => Set(ref _isOn, value); }

    public void Rename() => Raise(nameof(Text));

    public override string ToString() => Text;
}

/// <summary>
/// What the panels with a password have in common. The password is only in their fields, and gone from there as soon as it is used or the panel closes. All of them say
/// that this protection is against changing something by mistake, and that who has the file can read it.
/// </summary>
public abstract class LockPanel(WorkbookViewModel book, string titleKey) : PanelViewModel(book, titleKey)
{
    public override bool StartsAtTop => true;

    /// <summary>Whether it is on or off is what one has to know first.</summary>
    public override bool ShowsTop => true;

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

    /// <summary>Why it does not work like that.</summary>
    public string? Wrong
    {
        get;
        protected set => Set(ref field, value);
    }

    protected void Forget()
    {
        First = Second = "";
        Wrong = null;
    }

    public override void Closed() => Forget();

    /// <summary>The two fields say the same, or both nothing.</summary>
    protected bool IsReady()
    {
        // The same words once more are to be heard once more.
        Wrong = null;
        if (First == Second)
        {
            return true;
        }
        Wrong = Loc.Get(Second.Length == 0 ? "Password_Again" : "Password_Different");
        return false;
    }

    /// <summary>Takes the protection off, and says beside the field when the password is not the right one.</summary>
    protected bool TakeOff(Action act)
    {
        Wrong = null;
        if (!Book.FinishTyping())
        {
            return false;
        }
        try
        {
            act();
            Forget();
            return true;
        }
        catch (EditRefusedException e)
        {
            Wrong = Loc.F(e.Key, e.Args);
            return false;
        }
    }
}

/// <summary>The protection of the sheet in front.</summary>
public sealed class ProtectPanel : LockPanel
{
    /// <summary>What was allowed last; the next sheet begins with it.</summary>
    private static Permissions _last = Permissions.None;

    public ProtectPanel(WorkbookViewModel book)
        : base(book, "Protect_Title")
    {
        Ticks = [.. new[] { Permissions.Cells, Permissions.Columns, Permissions.Rows, Permissions.InsertRows, Permissions.InsertColumns, Permissions.DeleteRows, Permissions.DeleteColumns, Permissions.Sort, Permissions.Filter, Permissions.Pivots, Permissions.Links, Permissions.Objects }
            .Select(p => new PermissionTick(p, _last.HasFlag(p)))];
        OnCommand = new RelayCommand(TurnOn, () => Book.IsWorksheet && !IsOn);
        OffCommand = new RelayCommand(TurnOff, () => IsOn);
        OpenCellsCommand = new RelayCommand(() => Book.LockCells(false), () => Book.IsWorksheet && !IsOn);
        ShutCellsCommand = new RelayCommand(() => Book.LockCells(true), () => Book.IsWorksheet && !IsOn);
    }

    public IReadOnlyList<PermissionTick> Ticks { get; }

    public ICommand OnCommand { get; }

    public ICommand OffCommand { get; }

    public ICommand OpenCellsCommand { get; }

    public ICommand ShutCellsCommand { get; }

    public override ICommand? DefaultCommand => IsOn ? OffCommand : OnCommand;

    public bool IsOn => Book.IsProtected;

    public bool IsOff => !IsOn;

    public bool NeedsPassword => IsOn && Book.Sheet.Lock.HasPassword;

    public string State => Loc.F(NeedsPassword ? "Protect_OnPassword" : IsOn ? "Protect_On" : "Protect_Off", Book.Sheet.Name);

    /// <summary>Whether the selected cells are among those that can be written into.</summary>
    public string CellsText
    {
        get
        {
            if (!Book.IsWorksheet)
            {
                return "";
            }
            var (sheet, area) = (Book.Sheet, Book.Place.Area);
            // Of very many cells the first ones tell enough.
            var some = Enumerable.Range(0, (int)Math.Min(area.Count, 2000)).Select(i => Book.Book.Styles[sheet.StyleAt(area.Row1 + (i / area.Cols), area.Col1 + (i % area.Cols))].Locked).Distinct().ToList();
            return Loc.F(some.Count > 1 ? "Protect_CellsMixed" : some[0] ? "Protect_CellsAreShut" : "Protect_CellsAreOpen", A1.Range(area));
        }
    }

    /// <summary>What is allowed on this sheet, in words.</summary>
    public string Allowed => IsOn && Ticks.Where(t => Book.Sheet.Lock.May.HasFlag(t.May)).Select(t => t.Text).ToList() is { Count: > 0 } all ? Loc.F("Protect_Allowed", string.Join("; ", all)) : Loc.Get("Protect_AllowedNothing");

    private void TurnOn()
    {
        if (!IsReady())
        {
            return;
        }
        var (may, password) = (Ticks.Where(t => t.IsOn).Aggregate(Permissions.None, (all, t) => all | t.May), First);
        if (Book.Do(() => Editor.Protect(Book.Sheet, may, password)))
        {
            _last = may;
            Forget();
            Book.Shell.ShowToast(Loc.F(password.Length > 0 ? "Protect_DonePassword" : "Protect_Done", Book.Sheet.Name));
        }
        RaiseAll();
    }

    private void TurnOff()
    {
        if (TakeOff(() => Editor.Unprotect(Book.Sheet, First)))
        {
            Book.Shell.ShowToast(Loc.F("Protect_Undone", Book.Sheet.Name));
        }
        RaiseAll();
    }

    public override void PlaceChanged() => Raise(nameof(CellsText));

    public override void ContentChanged() => RaiseAll();

    public override void SheetChanged()
    {
        Forget();
        RaiseAll();
    }

    public override void LanguageChanged()
    {
        foreach (var t in Ticks)
        {
            t.Rename();
        }
        RaiseAll();
    }
}

/// <summary>The protection of the sheets themselves: which there are, how they are called, in which order they stand.</summary>
public sealed class ProtectBookPanel : LockPanel
{
    public ProtectBookPanel(WorkbookViewModel book)
        : base(book, "ProtectBook_Title")
    {
        OnCommand = new RelayCommand(TurnOn, () => IsOff);
        OffCommand = new RelayCommand(TurnOff, () => IsOn);
    }

    public ICommand OnCommand { get; }

    public ICommand OffCommand { get; }

    public override ICommand? DefaultCommand => IsOn ? OffCommand : OnCommand;

    public bool IsOn => Book.Book.IsStructureLocked;

    public bool IsOff => !IsOn;

    public bool NeedsPassword => IsOn && Book.Book.HasStructurePassword;

    public string State => Loc.Get(NeedsPassword ? "ProtectBook_OnPassword" : IsOn ? "ProtectBook_On" : "ProtectBook_Off");

    private void TurnOn()
    {
        var password = First;
        if (IsReady() && Book.Do(() => Editor.ProtectBook(password)))
        {
            Forget();
            Book.Shell.ShowToast(Loc.Get("ProtectBook_Done"));
        }
        RaiseAll();
    }

    private void TurnOff()
    {
        if (TakeOff(() => Editor.UnprotectBook(First)))
        {
            Book.Shell.ShowToast(Loc.Get("ProtectBook_Undone"));
        }
        RaiseAll();
    }

    public override void ContentChanged() => RaiseAll();
}

/// <summary>A step back (or forth) would take a protection off: its password is needed, or everything stays.</summary>
public sealed class UnlockPanel : LockPanel
{
    public override bool WorksTogether => true;

    private readonly bool _forward;
    private readonly long _step;

    public UnlockPanel(WorkbookViewModel book, bool forward)
        : base(book, "Unlock_Title")
    {
        _forward = forward;
        _step = Number;
        GoCommand = new RelayCommand(Go);
    }

    private long Number => _forward ? Book.Book.History.RedoNumber : Book.Book.History.UndoNumber;

    public ICommand GoCommand { get; }

    public override ICommand? DefaultCommand => GoCommand;

    public override bool StartsAtTop => false;

    public override bool ShowsTop => false;

    public string Text => Loc.Get(_forward ? "Unlock_Redo" : "Unlock_Undo");

    private void Go()
    {
        Wrong = null;
        if (_step != Number)
        {
            Book.ClosePanel();
            return;
        }
        if (Book.StepWith(_forward, First))
        {
            Forget();
            Book.ClosePanel();
            return;
        }
        Wrong = Loc.Get(First.Length == 0 ? "refused.passwordNeeded" : "refused.passwordWrong");
    }

    public override void ContentChanged()
    {
        if (_step != Number)
        {
            Book.ClosePanel();
        }
    }
}
