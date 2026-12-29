// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Sheets.Macros;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A recording in the list.</summary>
public sealed record RecordingItem(StoredRecording Stored, string About)
{
    public string Name => Stored.Name;

    /// <summary>One this program does not understand can only be deleted.</summary>
    public bool IsKnown => Stored.Digest is not null;

    public bool IsMacro => Stored.Macro is not null;

    public string PlayText => Loc.Get(IsMacro ? "Macro_Run" : "Record_Play");

    public string OpenText => Loc.Get(IsMacro ? "Macro_Edit" : "Record_Open");

    public string OpenHint => Loc.Get(IsMacro ? "Macro_EditHint" : "Record_OpenHint");

    public string DeleteText => Loc.Get(IsMacro ? "Macro_Delete" : "Record_Delete");
}

/// <summary>The recordings of the workbook.</summary>
public sealed class RecordingsPanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private readonly Action _changed;
    private IReadOnlyList<StoredRecording>? _read;

    public RecordingsPanel(WorkbookViewModel book)
        : base(book, "Record_Title")
    {
        OpenCommand = new RelayCommand(r => book.OpenStored(((RecordingItem)r!).Stored.Id));
        PlayCommand = new RelayCommand(r => book.PlayCommand.Execute(((RecordingItem)r!).Stored), _ => !book.IsRecording);
        ButtonCommand = new RelayCommand(r => book.LayButtonCommand.Execute(((RecordingItem)r!).Stored), r => r is RecordingItem i && book.LayButtonCommand.CanExecute(i.Stored));
        DeleteCommand = new RelayCommand(r => book.DeleteRecording(((RecordingItem)r!).Stored.Id));
        _changed = Read;
        book.ContentChanged += _changed;
        Read();
    }

    public ICommand NewCommand => Book.RecordCommand;

    public ICommand NewMacroCommand => Book.NewMacroCommand;

    public ICommand VbaCommand => Book.VbaCommand;

    /// <summary>There are macros written in Excel as well.</summary>
    public bool HasVba => Book.HasVba;

    public ICommand OpenCommand { get; }

    public ICommand PlayCommand { get; }

    public ICommand ButtonCommand { get; }

    public ICommand DeleteCommand { get; }

    public IReadOnlyList<RecordingItem> Items { get; private set; } = [];

    public bool IsEmpty => Items.Count == 0;

    public override bool StartsAtTop => true;

    private void Read()
    {
        if (ReferenceEquals(_read, Book.Book.Recordings))
        {
            return;
        }
        _read = Book.Book.Recordings;
        var now = _read.Select(r => new RecordingItem(r, r.Recording is { } known ? StepText.About(known) : r.Macro is { } macro ? Loc.F("Macro_About", macro.Text.TrimEnd().Split('\n').Length) : Loc.Get("Record_Unknown"))).ToList();
        if (!now.SequenceEqual(Items))
        {
            // Only then: the keyboard would be lost with the button it is on.
            Items = now;
            Raise(nameof(Items));
            Raise(nameof(IsEmpty));
        }
    }

    public override void LanguageChanged()
    {
        _read = null;
        Read();
        RaiseAll();
    }

    public override void Closed() => Book.ContentChanged -= _changed;
}

/// <summary>A step of a recording in the list.</summary>
public sealed class StepItem : ObservableObject
{
    public required MacroStep Step { get; set; }

    public required string Number { get; set => Set(ref field, value); }

    public required string What { get; set => Set(ref field, value); }

    public required string Where { get; set => Set(ref field, value); }

    public bool HasWhere => Where.Length > 0;

    public override string ToString() => $"{Number} {What}, {Where}";
}

/// <summary>One recording: its name, where it is played, and its steps, which can be moved and taken out.</summary>
public sealed class RecordingPanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private readonly Action _changed;
    private readonly string _id;
    private StoredRecording? _stored;
    private string _name = "";
    private StepItem? _selected;
    private bool _reading;

    /// <param name="book">The workbook.</param>
    /// <param name="id">Which one.</param>
    /// <param name="at">The step to begin with.</param>
    public RecordingPanel(WorkbookViewModel book, string id, int at = 0)
        : base(book, "Record_OneTitle")
    {
        _id = id;
        PlayCommand = new RelayCommand(() =>
        {
            Commit();
            if (_stored is { } r)
            {
                book.PlayCommand.Execute(r);
            }
        }, () => IsKnown && !book.IsRecording);
        ButtonCommand = new RelayCommand(() =>
        {
            Commit();
            book.LayButtonCommand.Execute(_stored);
        }, () => _stored is not null && book.LayButtonCommand.CanExecute(_stored));
        UpCommand = new RelayCommand(() => Move(-1), () => Index > 0);
        DownCommand = new RelayCommand(() => Move(1), () => Index >= 0 && Index < Items.Count - 1);
        RemoveCommand = new RelayCommand(Remove, () => _selected is not null);
        GoCommand = new RelayCommand(Go, () => _selected is { Step.At.Count: > 0 });
        DeleteCommand = new RelayCommand(() =>
        {
            // What has been typed about it goes with it.
            _name = _stored?.Name ?? "";
            if (book.DeleteRecording(_id))
            {
                book.Open(new RecordingsPanel(book));
            }
        });
        ListCommand = new RelayCommand(() => book.Open(new RecordingsPanel(book)));
        _changed = Read;
        book.ContentChanged += _changed;
        Read();
        _selected = Items.ElementAtOrDefault(at) ?? Items.FirstOrDefault();
    }

    public ICommand PlayCommand { get; }

    public ICommand ButtonCommand { get; }

    public ICommand UpCommand { get; }

    public ICommand DownCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand GoCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand ListCommand { get; }

    /// <summary>Enter in the field with the name.</summary>
    public override ICommand DefaultCommand => field ??= new RelayCommand(() =>
    {
        Commit();
        Book.BackToSheet();
    });

    public override bool StartsAtTop => true;

    public bool IsKnown => _stored?.Recording is not null;

    public bool IsUnknown => _stored is { Recording: null };

    /// <summary>It was deleted, or making it was undone, while it is shown here.</summary>
    public bool IsGone => _stored is null;

    public string Name { get => _name; set => Set(ref _name, value); }

    public ObservableCollection<StepItem> Items { get; } = [];

    public string StepsText => Loc.F("Record_Steps", Items.Count);

    public StepItem? Selected
    {
        get => _selected;
        set
        {
            // The list tells of none while its lines are changed; there is always one.
            if (!_reading && value is not null && Set(ref _selected, value))
            {
                RaiseSelected();
            }
        }
    }

    private int Index => _selected is null ? -1 : Items.IndexOf(_selected);

    private void RaiseSelected()
    {
        Raise(nameof(HasLists));
        Raise(nameof(Follows));
        CommandManager.InvalidateRequerySuggested();
    }

    // ---- Where it is played ----

    public IReadOnlyList<Option<PlayWhere>> Places => [.. Enum.GetValues<PlayWhere>().Select(w => new Option<PlayWhere>(w, Loc.Get("PlayWhereLong_" + w)))];

    public Option<PlayWhere>? PlacesNow
    {
        get => _stored?.Recording is { } r ? Places.First(p => p.Value == r.Where) : null;
        set
        {
            if (!_reading && value is not null && _stored?.Recording is { } r && r.Where != value.Value)
            {
                Change(r with { Where = value.Value });
            }
        }
    }

    // ---- The step that is chosen ----

    /// <summary>It works on a list, which may be longer another time.</summary>
    public bool HasLists => _selected is { Step.Lists.Count: > 0 };

    public bool Follows
    {
        get => _selected is { Step.Follows: true };
        set
        {
            if (!_reading && _stored?.Recording is { } r && Index is >= 0 and var i && r.Steps[i].Follows != value)
            {
                Change(r with { Steps = [.. r.Steps.Select((s, n) => n == i ? s with { Exact = !value } : s)] });
            }
        }
    }

    private void Move(int by)
    {
        if (_stored?.Recording is { } r && Index is >= 0 and var i && i + by >= 0 && i + by < r.Steps.Count)
        {
            var steps = r.Steps.ToList();
            (steps[i], steps[i + by]) = (steps[i + by], steps[i]);
            // The chosen line goes along with its step.
            Change(r with { Steps = steps }, i + by);
        }
    }

    private void Remove()
    {
        if (_stored?.Recording is { } r && Index is >= 0 and var i)
        {
            Change(r with { Steps = [.. r.Steps.Where((_, n) => n != i)] }, Math.Min(i, r.Steps.Count - 2));
        }
    }

    /// <summary>Shows the cells of the step, where they were when it was recorded.</summary>
    private void Go()
    {
        if (_selected is { Step: { At.Count: > 0 } step } && _stored?.Recording is { } r)
        {
            var sheet = r.Where != PlayWhere.SamePlace && string.Equals(step.On, r.Home, StringComparison.OrdinalIgnoreCase) && Book.IsWorksheet ? Book.Sheet : r.FindSheet(Book.Book, step.On);
            if (sheet is null)
            {
                Book.Shell.ShowToast(Loc.F("Go_NoSheet", step.On));
                return;
            }
            Book.GoTo(sheet, step.At[0]);
        }
    }

    private void Change(Recording after, int select = -1)
    {
        Commit();
        if (_stored?.Recording is not { } before)
        {
            return;
        }
        // The name may just have been changed.
        if (Book.ChangeRecording(before, after with { Name = _stored.Name }) && select >= 0)
        {
            Selected = Items.ElementAtOrDefault(select);
        }
        RaiseAll();
    }

    // ---- Reading ----

    private void Read()
    {
        if (_reading)
        {
            return;
        }
        var now = Book.Book.Recordings.FirstOrDefault(r => r.Id == _id);
        if (_stored is not null && ReferenceEquals(now, _stored))
        {
            return;
        }
        var typed = _stored is not null && _name != _stored.Name ? _name : null;
        var index = Index;
        _reading = true;
        try
        {
            _stored = now;
            _name = typed ?? now?.Name ?? "";
            var steps = now?.Recording?.Steps ?? [];
            for (var i = 0; i < steps.Count; i++)
            {
                var (number, what, where) = (Loc.F("Record_StepNumber", i + 1), StepText.What(steps[i]), StepText.Where(now!.Recording!, steps[i], Book.Book));
                if (i < Items.Count)
                {
                    // The lines stay the same objects: the keyboard would be lost with the one it is on.
                    (Items[i].Step, Items[i].Number, Items[i].What, Items[i].Where) = (steps[i], number, what, where);
                }
                else
                {
                    Items.Add(new StepItem { Step = steps[i], Number = number, What = what, Where = where });
                }
            }
            while (Items.Count > steps.Count)
            {
                Items.RemoveAt(Items.Count - 1);
            }
            _selected = Items.ElementAtOrDefault(Math.Clamp(index, 0, Math.Max(0, Items.Count - 1)));
            RaiseAll();
        }
        finally
        {
            _reading = false;
        }
    }

    public override void LanguageChanged()
    {
        _stored = null;
        Read();
    }

    public override void Commit()
    {
        if (_stored is not { } stored || _name.Trim() == stored.Name || !Book.Book.Recordings.Contains(stored))
        {
            return;
        }
        var name = _name;
        _name = stored.Name;
        if (stored.Recording is { } r)
        {
            Book.ChangeRecording(r, r with { Name = name });
        }
        Raise(nameof(Name));
    }

    public override void FieldLeft() => Commit();

    public override void Closed()
    {
        Commit();
        Book.ContentChanged -= _changed;
    }
}

/// <summary>A list that always shows the line that is chosen, also when it was not chosen by hand.</summary>
public static class KeepInView
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(KeepInView), new PropertyMetadata(false, (o, e) =>
    {
        if (o is ListBox list && e.NewValue is true)
        {
            list.SelectionChanged += (_, _) => Show(list);
            list.Loaded += (_, _) => Show(list);
        }
    }));

    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);

    public static void SetOn(DependencyObject o, bool value) => o.SetValue(OnProperty, value);

    private static void Show(ListBox list)
    {
        if (list.SelectedItem is { } chosen)
        {
            list.ScrollIntoView(chosen);
        }
    }
}
