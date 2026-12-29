// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Common.Localization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Sheets.Slicers;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A column a slicer can be made for.</summary>
public sealed class SliceColumn(string name, string about, ICommand add, ICommand? addTime)
{
    public string Name { get; } = name;

    public string About { get; } = about;

    public ICommand AddCommand { get; } = add;

    public ICommand? AddTimeCommand { get; } = addTime;

    public bool HasDays => AddTimeCommand is not null;

    /// <summary>What a screen reader says of the button.</summary>
    public string Spoken => $"{Name}, {About}";

    public string SpokenTime => Loc.F("Slicer_AddTimeOf", Name);

    public override string ToString() => Spoken;
}

/// <summary>Something to be switched on and off: an item of a slicer, or a pivot table it filters.</summary>
public sealed class SliceLine(string key, string text, Action<SliceLine> pressed) : ObservableObject
{
    private bool _isOn;
    private string _note = "";

    public string Key { get; } = key;

    public string Text { get; } = text;

    /// <summary>What is worth knowing about it: nothing is left of it under the other filters.</summary>
    public string Note { get => _note; set => Set(ref _note, value); }

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn != value)
            {
                _isOn = value;
                pressed(this);
                Raise();
            }
        }
    }

    internal void Put(bool on)
    {
        if (_isOn != on)
        {
            _isOn = on;
            Raise(nameof(IsOn));
        }
    }

    public override string ToString() => _note.Length > 0 ? $"{Text}, {_note}" : Text;
}

/// <summary>A colour for a slicer.</summary>
public sealed record SliceColor(string Style, Brush Brush, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// Slicers and timelines: making one for a column of the table or pivot table the user is in, and for the chosen one everything that can be
/// done in its window with the mouse, for the keyboard and for screen readers, and how it looks.
/// </summary>
public sealed class SlicerPanel : PanelViewModel
{
    public override bool IsEntered => true;

    private readonly Action _changed;
    private SlicerView? _view;
    private (string? Table, string? Pivot) _source;
    private string _caption = "", _from = "", _to = "";
    private (string, string) _days = ("", "");
    private bool _reading;
    private bool _wantsNew;
    private bool _committing;

    public SlicerPanel(WorkbookViewModel book)
        : base(book, "Slicer_Title")
    {
        ClearCommand = new RelayCommand(() => Book.ClearSlicer(_view!), () => _view is { Info.Filters: true });
        NewCommand = new RelayCommand(() =>
        {
            Commit();
            _wantsNew = true;
            Book.ChoosePicture(null);
            Read();
        }, () => _view is not null);
        DeleteCommand = new RelayCommand(Delete, () => _view is not null);
        DaysCommand = new RelayCommand(EnterDays, () => _view is not null);
        MoveCommand = new RelayCommand(way => Move((string)way! == "on" ? 1 : -1), _ => _view is { Info: { IsTimeline: true, Filters: true } });
        ColorCommand = new RelayCommand(c => Look(new SlicerLook { Style = ((SliceColor)c!).Style }));
        _changed = Read;
        book.ContentChanged += _changed;
        book.PictureChosen += _changed;
        Read();
    }

    public override void Closed()
    {
        Commit();
        Book.ContentChanged -= _changed;
        Book.PictureChosen -= _changed;
    }

    public ICommand ClearCommand { get; }

    public ICommand NewCommand { get; }

    public ICommand DeleteCommand { get; }

    public string DeleteText => Loc.Get(IsTimeline ? "Slicer_DeleteTime" : "Slicer_Delete");

    /// <summary>The days that have been typed in.</summary>
    public ICommand DaysCommand { get; }

    /// <summary>The month before or after the one that is chosen, and so on.</summary>
    public ICommand MoveCommand { get; }

    public ICommand ColorCommand { get; }

    public override string Title => Loc.Get(IsTimeline ? "Slicer_TimeTitle" : "Slicer_Title");

    public override bool StartsAtTop => true;

    public override ICommand? DefaultCommand => IsTimeline ? DaysCommand : null;

    public override void PlaceChanged() => Read();

    public override void ContentChanged() => Read();

    public override void LanguageChanged()
    {
        Items.Clear();
        Columns.Clear();
        _source = default;
        Read();
        RaiseAll();
    }

    // ---- A new one ----

    public bool IsNew => _view is null;

    public ObservableCollection<SliceColumn> Columns { get; } = [];

    /// <summary>The table or pivot table a new one would filter.</summary>
    public string SourceText { get; private set; } = "";

    public bool HasSource => Columns.Count > 0;

    /// <summary>Why there is nothing to choose from.</summary>
    public string? Reason { get; private set; }

    /// <summary>The one the user is in; when there is only one on the sheet, that one.</summary>
    private (TableInfo? Table, PivotTable? Pivot) Source()
    {
        if (!Book.IsWorksheet)
        {
            return default;
        }
        if (Book.CurrentPivot is { } pivot)
        {
            return (null, pivot);
        }
        if (Book.CurrentTable is { } table)
        {
            return (table, null);
        }
        var tables = Book.Book.Tables.Where(t => t.Sheet == Book.Sheet).Take(2).ToList();
        var pivots = Book.Sheet.Pivots.All;
        return (tables.Count, pivots.Count) switch { (1, 0) => (tables[0], null), (0, 1) => (null, pivots[0]), _ => default };
    }

    private IReadOnlyList<SliceField>? _known;
    private (string? Part, object? Package, long Step) _knownAt;

    private void ReadSource()
    {
        var (table, pivot) = Source();
        Reason = null;
        if (table is null && pivot is null)
        {
            Columns.Clear();
            SourceText = "";
            Reason = Loc.Get("Slicer_NoSource");
        }
        else
        {
            SourceText = Loc.F(table is not null ? "Slicer_ForTable" : "Slicer_ForPivot", table?.Name ?? pivot!.Name);
            IReadOnlyList<SliceField> fields = [];
            try
            {
                // Reading a long list takes a moment, and this is asked with every step of the cursor.
                (string?, object?, long) state = (table?.Part ?? pivot!.Part, Book.Book.Package, Book.Book.History.Position);
                if (_known is null || _knownAt != state)
                {
                    (_known, _knownAt) = (null, state);
                    _known = table is not null ? Editor.SliceFields(table) : Editor.SliceFields(pivot!);
                }
                fields = _known;
            }
            catch (EditRefusedException e)
            {
                Reason = Loc.F(e.Key, e.Args);
            }
            var now = (table?.Part, pivot?.Part);
            if (now != _source || !Columns.Select(c => c.Name).SequenceEqual(fields.Select(f => f.Name)))
            {
                Columns.Clear();
                foreach (var f in fields)
                {
                    var column = f.Name;
                    Columns.Add(new SliceColumn(column, f.Different >= 1000 ? Loc.Get("Slicer_VeryMany") : Loc.F("Slicer_Different", f.Different), new RelayCommand(() => Add(column, false)), f.HasDays && pivot is not null ? new RelayCommand(() => Add(column, true)) : null));
                }
                _source = now;
            }
        }
        foreach (var name in new[] { nameof(SourceText), nameof(HasSource), nameof(Reason) })
        {
            Raise(name);
        }
    }

    private void Add(string column, bool timeline)
    {
        var (table, pivot) = Source();
        _wantsNew = false;
        if (table is not null || pivot is not null)
        {
            Book.AddSlicer(table, pivot, column, timeline);
        }
    }

    // ---- The chosen one ----

    public bool IsTimeline => _view is { Slicer.IsTimeline: true };

    public bool IsSlicer => _view is { Slicer.IsTimeline: false };

    /// <summary>What is chosen, in words.</summary>
    public string Said => _view?.Info.Said(Book.Book.Culture) ?? "";

    /// <summary>Why nothing can be chosen in it.</summary>
    public string? Problem { get; private set; }

    public bool Works => _view is not null && Problem is null;

    public ObservableCollection<SliceLine> Items { get; } = [];

    /// <summary>There are more items than the list takes.</summary>
    public string MoreText { get; private set; } = "";

    private const int MostItems = 5000;

    public string Caption { get => _caption; set => Set(ref _caption, value); }

    public IReadOnlyList<Option<int>> ColumnChoices { get; } = [.. Enumerable.Range(1, 6).Select(n => new Option<int>(n, n.ToString(CultureInfo.CurrentCulture)))];

    public Option<int>? ColumnCount
    {
        get => _view is null ? null : ColumnChoices.FirstOrDefault(c => c.Value == _view.Slicer.Columns);
        set
        {
            if (!_reading && value is not null)
            {
                Look(new SlicerLook { Columns = value.Value });
            }
        }
    }

    public bool IsFalling
    {
        get => _view?.Slicer.Cache.IsFalling == true;
        set => Look(new SlicerLook { IsFalling = value });
    }

    public bool HidesEmpties
    {
        get => _view?.Slicer.Cache.HidesEmpties == true;
        set => Look(new SlicerLook { HidesEmpties = value });
    }

    public IReadOnlyList<SliceColor> Colors { get; private set; } = [];

    // ---- Several pivot tables ----

    public ObservableCollection<SliceLine> Pivots { get; } = [];

    public bool HasPivots => Pivots.Count > 1;

    // ---- Time ----

    public string From { get => _from; set => Set(ref _from, value); }

    public string To { get => _to; set => Set(ref _to, value); }

    public IReadOnlyList<Option<TimeLevel>> Levels { get; private set; } = [];

    public Option<TimeLevel>? Level
    {
        get => _view is null ? null : Levels.FirstOrDefault(l => l.Value == _view.Slicer.Level);
        set
        {
            if (!_reading && value is not null && _view is not null && value.Value != _view.Slicer.Level)
            {
                Book.SetTimeLevel(_view, value.Value);
            }
        }
    }

    private string DayText(double day) => NumberFormat.For(BuiltInFormats.ShortDate).Format(day, Book.Book.Culture, false).Text;

    private void EnterDays()
    {
        if (_view is null)
        {
            return;
        }
        if (_from.Trim().Length == 0 && _to.Trim().Length == 0)
        {
            Book.ClearSlicer(_view);
            return;
        }
        double? Day(string text, bool last) => text.Trim().Length == 0 ? _view.Slicer.Cache.Bounds is var (from, to) ? last ? to : from : null : InputParser.TryNumber(text.Trim(), Book.Book.Culture, false, out var day) && day is >= 1 and <= Serial.Max ? day : null;
        if (Day(_from, false) is not { } first || Day(_to, true) is not { } end)
        {
            Book.Shell.ShowToast(Loc.Get("Slicer_BadDay"));
            return;
        }
        Book.ChooseDays(_view, (first, end));
    }

    /// <summary>As much time as is chosen now, right after it or right before it.</summary>
    private void Move(int way)
    {
        if (_view is not { Info: { Filters: true } info } || _view.Slicer.Cache.Chosen is not var (from, to))
        {
            return;
        }
        var on = Enumerable.Range(0, info.Time.Count).Where(i => info.Time[i].IsOn).ToList();
        if (on.Count > 0 && info.Time[on[0]].From == from && info.Time[on[^1]].To == to)
        {
            // Whole months stay whole months, however long they are.
            int first = on[0] + (way * on.Count), last = on[^1] + (way * on.Count);
            if (first < 0 || last >= info.Time.Count)
            {
                Book.Shell.ShowToast(Loc.Get("Slicer_NoMoreTime"));
                return;
            }
            Book.ChooseDays(_view, (info.Time[first].From, info.Time[last].To));
            return;
        }
        var length = to - from + 1;
        Book.ChooseDays(_view, (from + (way * length), to + (way * length)));
    }

    // ---- Reading and changing ----

    private void Read()
    {
        if (_reading)
        {
            return;
        }
        _reading = true;
        try
        {
            var chosen = Book.ChosenPicture?.Slicer;
            _wantsNew &= chosen is null;
            if (chosen is null && _view is not null && !_wantsNew && Book.Current(_view) is { } still && still.Slicer.Sheet == Book.Sheet)
            {
                // A click into the table does not take the panel away from the slicer.
                chosen = still;
            }
            var other = chosen?.Slicer.Name != _view?.Slicer.Name || chosen?.Slicer.Sheet != _view?.Slicer.Sheet;
            var typed = !other && _view is not null && _caption != _view.Slicer.Caption ? _caption : null;
            _view = chosen;
            if (_view is null)
            {
                Items.Clear();
                Pivots.Clear();
                ReadSource();
            }
            else
            {
                ReadSlicer(other, typed);
            }
        }
        finally
        {
            _reading = false;
        }
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
    }

    private void ReadSlicer(bool other, string? typed)
    {
        var slicer = _view!.Slicer;
        Problem = Editor.SliceProblem(slicer.Cache) is { } e ? Loc.F(e.Key, e.Args) : null;
        _caption = typed ?? slicer.Caption;
        if (other || Colors.Count == 0)
        {
            var palette = Book.Book.Styles.Colors;
            Colors = [.. Enumerable.Range(1, 6).Select(n => new SliceColor((slicer.IsTimeline ? "TimeSlicerStyleLight" : "SlicerStyleLight") + n, new SolidColorBrush(CellPainter.ToColor(palette.Theme(n + 3))), Loc.F("Slicer_Color", n)))];
        }
        if (slicer.IsTimeline)
        {
            Items.Clear();
            Levels = [.. Enum.GetValues<TimeLevel>().Select(l => new Option<TimeLevel>(l, Loc.Get("Slicer_" + l)))];
            // What is just being typed stays, as long as nothing else has been chosen.
            var now = slicer.Cache.Chosen is var (from, to) ? (DayText(from), DayText(to)) : ("", "");
            if (other || now != _days)
            {
                (_from, _to) = _days = now;
            }
        }
        else
        {
            ReadItems(other);
        }
        ReadPivots();
    }

    /// <summary>The items in a steady order: in the slicer those without data go to its end, but the keyboard is on one of these.</summary>
    private void ReadItems(bool other)
    {
        var all = _view!.All.Where(i => !i.IsGone).Take(MostItems).ToList();
        MoreText = _view.All.Count > MostItems ? Loc.F("Slicer_Many", MostItems, _view.All.Count) : "";
        if (other || !Items.Select(i => i.Key).ToHashSet().SetEquals(all.Select(i => i.Name)))
        {
            Items.Clear();
            foreach (var i in all)
            {
                Items.Add(new SliceLine(i.Name, SlicerInfo.NameOf(i), Pressed));
            }
        }
        var now = all.GroupBy(i => i.Name).ToDictionary(g => g.Key, g => g.First());
        foreach (var line in Items)
        {
            line.Put(now[line.Key].IsOn);
            line.Note = now[line.Key].HasData ? "" : Loc.Get("Slicer_NoData");
        }
    }

    private void Pressed(SliceLine line)
    {
        if (_reading || _view is null)
        {
            return;
        }
        var chosen = _view.All.Where(i => i.IsOn).Select(i => i.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (line.IsOn)
        {
            chosen.Add(line.Key);
        }
        else
        {
            chosen.Remove(line.Key);
        }
        if (chosen.Count == 0)
        {
            Book.Shell.ShowToast(Loc.Get("Slicer_AllAgain"));
        }
        Book.ChooseItems(_view, chosen.Count == 0 ? null : chosen);
        Read();
    }

    private void ReadPivots()
    {
        var all = _view!.Slicer.Cache.IsOfTable ? [] : Editor.SliceTables(_view.Slicer.Cache);
        string TextOf(PivotTable t) => t.Sheet == _view!.Slicer.Sheet ? t.Name : Loc.F("Slicer_PivotOn", t.Name, t.Sheet.Name);
        if (!Pivots.Select(p => p.Key).SequenceEqual(all.Select(t => t.Table.Part)))
        {
            Pivots.Clear();
            foreach (var (t, _) in all)
            {
                Pivots.Add(new SliceLine(t.Part, TextOf(t), Connect));
            }
        }
        foreach (var (line, (_, on)) in Pivots.Zip(all))
        {
            line.Put(on);
        }
    }

    private void Connect(SliceLine line)
    {
        if (_reading || _view is null)
        {
            return;
        }
        var wanted = Pivots.Where(p => p.IsOn).Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tables = Editor.SliceTables(_view.Slicer.Cache).Where(t => wanted.Contains(t.Table.Part)).Select(t => t.Table).ToList();
        if (Book.Do(() => Editor.ConnectSlicer(_view.Slicer, tables)))
        {
            Book.WidenFor(tables.Select(t => t.Part));
        }
        Read();
    }

    private void Look(SlicerLook look)
    {
        if (!_reading && _view is not null)
        {
            Book.Do(() => Editor.SetSlicerLook(_view.Slicer, look));
            Read();
        }
    }

    public override void Commit()
    {
        // Every edit asks the panel first to enter what has been typed: this one as well.
        if (!_committing && _view is not null && _caption.Trim().Length > 0 && _caption != _view.Slicer.Caption && Book.Current(_view) is { } now)
        {
            _committing = true;
            try
            {
                var caption = _caption;
                Book.Do(() => Editor.SetSlicerLook(now.Slicer, new SlicerLook { Caption = caption }));
            }
            finally
            {
                _committing = false;
            }
        }
    }

    public override void FieldLeft() => Commit();

    private void Delete()
    {
        var slicer = Book.Current(_view)?.Slicer;
        if (slicer is not null && Book.Do(() => Editor.DeleteSlicer(slicer)))
        {
            _view = null;
            Book.ChoosePicture(null, gone: true);
            Book.Shell.ShowToast(Loc.Get("Slicer_Deleted"));
            Read();
        }
    }
}
