// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A panel about something the user adds to a pivot table. It keeps to that table, whatever is selected, and closes when the table has gone.</summary>
public abstract class PivotPartPanel : PanelViewModel
{
    private readonly string _part;
    private long _seen;

    private protected PivotPartPanel(WorkbookViewModel book, PivotTable table, string titleKey)
        : base(book, titleKey)
    {
        (_part, Sheet) = (table.Part, table.Sheet);
        BackCommand = new RelayCommand(() =>
        {
            GoToTable();
            Book.Open(new PivotPanel(Book));
        });
    }

    /// <summary>Back to the panel with everything about the table.</summary>
    public ICommand BackCommand { get; }

    private Sheet Sheet { get; }

    private protected PivotTable? Table => Book.Book.Sheets.Contains(Sheet) ? Sheet.Pivots.All.FirstOrDefault(p => p.Part == _part) : null;

    /// <summary>Brings the table to the front: what is changed is to be seen, and what is said is said about it.</summary>
    private void GoToTable()
    {
        if (Table is not { } table)
        {
            return;
        }
        if (Book.Sheet != Sheet)
        {
            Book.Show(Sheet);
        }
        if (!table.Has(Book.Place.Active.Row, Book.Place.Active.Col))
        {
            Book.Place.Go(table.Body.Row1, table.Body.Col1);
        }
    }

    /// <summary>Which table it is about.</summary>
    public string TableText => Table is { } t ? Loc.F("Pivot_PartOf", t.Sheet.Name, A1.Range(t.Full)) : "";

    public override bool StartsAtTop => true;

    /// <summary>Why nothing can be done with the table.</summary>
    public string? Reason { get; private set; }

    public bool CanDo => Reason is null;

    /// <summary>Why the last press of a button has done nothing.</summary>
    public string? Problem
    {
        get;
        private protected set => Set(ref field, value);
    }

    /// <summary>Reads what the table has.</summary>
    private protected abstract void Read(PivotTable table);

    private protected void Look()
    {
        _seen = Book.Book.History.Position;
        if (Table is not { } table)
        {
            Book.ClosePanel();
            return;
        }
        Reason = null;
        try
        {
            if (!Book.FindOut(() => Editor.PivotProblem(table) is { } problem ? throw problem : true))
            {
                Reason = Loc.Get("Busy_CalledOff");
            }
            else
            {
                Read(table);
            }
        }
        catch (EditRefusedException e)
        {
            Reason = Loc.F(e.Key, e.Args);
        }
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
    }

    public override void ContentChanged()
    {
        if (Book.Book.History.Position != _seen)
        {
            Look();
        }
    }

    public override void PlaceChanged()
    {
    }

    public override void SheetChanged() => ContentChanged();

    public override void LanguageChanged() => Look();

    /// <summary>Changes the table; the reason is told in the panel when that cannot be done.</summary>
    private protected bool Do(Func<PivotTable, PivotDone> act, string said)
    {
        if (!Book.FinishTyping() || Table is not { } table)
        {
            return false;
        }
        if (Book.Sheet != Sheet)
        {
            GoToTable();
        }
        PivotDone? done = null;
        EditRefusedException? why = null;
        Problem = null;
        Book.Do(() =>
        {
            try
            {
                done = act(table);
            }
            catch (EditRefusedException e)
            {
                // It is told here, where it can be put right.
                why = e;
            }
        });
        if (done is null)
        {
            Problem = why is null ? null : Loc.F(why.Key, why.Args);
            return false;
        }
        Book.WidenFor([done.Table.Part]);
        Look();
        Book.TellOfPivot(done, said);
        return true;
    }
}

/// <summary>Entries of a column put together by hand under a name: "Garden" and "Market" are "outside".</summary>
public sealed class PivotGroupsPanel : PivotPartPanel
{
    private string? _column;
    private string? _group;
    private string _name = "";
    private bool _busy;
    private IReadOnlyList<string> _columns = [];
    private PivotHand? _hand;

    /// <summary>What the entries on the sheet were when the panel opened.</summary>
    private IReadOnlyList<string>? _selected;

    public PivotGroupsPanel(WorkbookViewModel book, PivotTable table)
        : base(book, table, "PivotGroups_Title")
    {
        SaveCommand = new RelayCommand(Save, () => CanDo && HasColumn && Name.Trim().Length > 0 && Items.Any(i => i.IsOn));
        RemoveCommand = new RelayCommand(Remove, () => CanDo && _group is not null);
        RemoveAllCommand = new RelayCommand(RemoveAll, () => HasGroups);
        TakeCommand = new RelayCommand(Take);
        if (book.Sheet == table.Sheet && Editor.PivotItemsAt(table, book.Place.Areas) is var (column, items))
        {
            (_column, _selected) = (column, items);
        }
        Look();
    }

    public ICommand SaveCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand RemoveAllCommand { get; }

    /// <summary>Ticks what is selected in the table.</summary>
    public ICommand TakeCommand { get; }

    public override ICommand? DefaultCommand => SaveCommand;

    private protected override void Read(PivotTable table)
    {
        _columns = Editor.PivotColumnsToGroup(table);
        _column = _columns.FirstOrDefault(c => string.Equals(c, _column, StringComparison.OrdinalIgnoreCase)) ?? _columns.FirstOrDefault();
        _hand = _column is null ? null : Editor.PivotPartiesOf(table, _column);
        _group = _hand?.Groups.FirstOrDefault(g => string.Equals(g.Name, _group, StringComparison.CurrentCultureIgnoreCase))?.Name;
        var chosen = _selected;
        _selected = null;
        if (chosen is null && _isTouched && _read == (_column, _group))
        {
            // Something else has changed meanwhile: what is ticked and typed here stays.
            var (ticked, name) = (Items.Where(i => i.IsOn).Select(i => _names[i.Column]).ToHashSet(), _name);
            ReadItems(null);
            _busy = true;
            foreach (var i in Items)
            {
                i.IsOn = ticked.Contains(_names[i.Column]);
            }
            _busy = false;
            _name = name;
            return;
        }
        if (chosen is not null && _hand?.Groups.FirstOrDefault(g => chosen.Count == 1 && g.Name == chosen[0]) is { } one)
        {
            // The name of a group was selected: this one is meant.
            (_group, chosen) = (one.Name, null);
        }
        ReadItems(chosen);
    }

    /// <param name="chosen">The entries to be ticked for a new group; the name of a group stands for all in it.</param>
    private void ReadItems(IReadOnlyList<string>? chosen)
    {
        (_isTouched, _read) = (false, (_column, _group));
        _name = _group ?? Enumerable.Range(1, 10_000).Select(n => Loc.F("PivotGroups_Name", n)).First(n => !IsTaken(n));
        var all = new List<(string Name, string? Group)>();
        foreach (var g in _hand?.Groups ?? [])
        {
            all.AddRange(g.Items.Select(i => (i, (string?)g.Name)));
        }
        all.AddRange((_hand?.Alone ?? []).Select(i => (i, (string?)null)));
        bool IsOn((string Name, string? Group) i) => _group is not null ? i.Group == _group : chosen?.Contains(i.Name) == true || i.Group is not null && chosen?.Contains(i.Group) == true;
        // In the order of the column; an entry that is in another group says so.
        _names = [.. all.OrderBy(i => i.Name, StringComparer.CurrentCulture).Select(i => i.Name)];
        var byName = all.ToLookup(i => i.Name);
        Items = [.. _names.Distinct().Select((n, at) => (byName[n].First(), at)).Select(p => new ColumnTick(p.at, p.Item1.Group is { } g && g != _group ? Loc.F("PivotGroups_In", p.Item1.Name, g) : p.Item1.Name, IsOn(p.Item1), Ticked))];
        _names = [.. _names.Distinct()];
        Problem = null;
    }

    private List<string> _names = [];

    /// <summary>The user has ticked or typed something that is not in the table yet.</summary>
    private bool _isTouched;
    private (string? Column, string? Group) _read;

    private bool IsTaken(string name) => _hand?.Groups.Any(g => string.Equals(g.Name, name, StringComparison.CurrentCultureIgnoreCase)) == true || _hand?.Alone.Contains(name, StringComparer.CurrentCultureIgnoreCase) == true;

    private void Ticked()
    {
        if (!_busy)
        {
            _isTouched = true;
            Problem = null;
            Raise(nameof(Chosen));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    // ---- What can be put together ----

    public bool HasColumn => _column is not null;

    public string? NoColumn => CanDo && !HasColumn ? Loc.Get("PivotGroups_NoColumn") : null;

    public bool HasColumns => _columns.Count > 1;

    public IReadOnlyList<Option<string>> Columns => [.. _columns.Select(c => new Option<string>(c, c))];

    public Option<string>? Column
    {
        get => Columns.FirstOrDefault(c => c.Value == _column);
        set
        {
            if (value is not null && value.Value != _column)
            {
                (_column, _group) = (value.Value, null);
                Look();
            }
        }
    }

    public string ColumnText => _column is null ? "" : Loc.F("PivotGroups_Of", _column);

    // ---- Which group ----

    public bool HasGroups => _hand is { Groups.Count: > 0 };

    /// <summary>A new one, or one of those there are.</summary>
    public IReadOnlyList<Option<string?>> Groups => [new(null, Loc.Get("PivotGroups_New")), .. (_hand?.Groups ?? []).Select(g => new Option<string?>(g.Name, g.Name + ": " + string.Join(", ", g.Items.Take(4)) + (g.Items.Count > 4 ? "…" : "")))];

    public Option<string?>? Group
    {
        get => Groups.FirstOrDefault(g => g.Value == _group);
        set
        {
            if (value is not null && value.Value != _group)
            {
                _group = value.Value;
                ReadItems(null);
                RaiseAll();
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool IsGroup => _group is not null;

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value))
            {
                _isTouched = true;
                Problem = null;
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public IReadOnlyList<ColumnTick> Items { get; private set; } = [];

    /// <summary>How many are ticked, for whoever cannot see all of them at once.</summary>
    public string Chosen => Loc.F("PivotGroups_Chosen", Items.Count(i => i.IsOn));

    public string SaveText => Loc.Get(_group is null ? "PivotGroups_Make" : "PivotGroups_Save");

    private void Take()
    {
        if (Table is { } table && Book.Sheet == table.Sheet && Editor.PivotItemsAt(table, Book.Place.Areas) is var (column, items) && _hand is not null)
        {
            if (!string.Equals(column, _column, StringComparison.OrdinalIgnoreCase))
            {
                (_column, _group, _selected) = (column, null, items);
                Look();
                return;
            }
            var wanted = items.Concat(_hand.Groups.Where(g => items.Contains(g.Name)).SelectMany(g => g.Items)).ToHashSet();
            _busy = true;
            foreach (var i in Items)
            {
                i.IsOn |= wanted.Contains(_names[i.Column]);
            }
            _busy = false;
            Ticked();
            return;
        }
        Problem = Loc.Get("PivotGroups_NothingSelected");
    }

    private void Save()
    {
        var (column, old, name) = (_column!, _group, Name.Trim());
        List<string> items = [.. Items.Where(i => i.IsOn).Select(i => _names[i.Column])];
        if (old is null && _hand?.Groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.CurrentCultureIgnoreCase)) is { } there)
        {
            // Whoever makes a new one does not mean to put them into another.
            Problem = Loc.F("PivotGroups_IsThere", there.Name);
            return;
        }
        _isTouched = false;
        if (Do(t => Editor.GroupPivot(t, column, items, name, null, old), Loc.F(old is null ? "PivotGroups_Made" : "PivotGroups_Saved", name)))
        {
            // The next one is a new group again.
            _group = null;
            ReadItems(null);
            RaiseAll();
        }
        else
        {
            _isTouched = true;
        }
    }

    private void Remove()
    {
        var (column, group) = (_column!, _group!);
        Do(t => Editor.UngroupPivot(t, column, group), Loc.F("PivotGroups_Removed", group));
    }

    private void RemoveAll()
    {
        var column = _column!;
        Do(t => Editor.UngroupPivot(t, column, null), Loc.F("PivotGroups_RemovedAll", column));
    }
}

/// <summary>Results a pivot table works out from its sums: "Amount / Pieces", "Amount * 1.27".</summary>
public sealed class PivotFieldPanel : PivotPartPanel
{
    private const int MostButtons = 30;

    private IReadOnlyList<PivotOwnField> _fields = [];
    private PivotDesk? _desk;
    private string? _field;
    private string _name = "";
    private string _formula = "";
    private bool _fresh = true;
    private (string Name, string Formula) _read;

    /// <summary>What is wrong is told when the user stops typing, not at every letter.</summary>
    private readonly DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private string? _wrong;

    public PivotFieldPanel(WorkbookViewModel book, PivotTable table)
        : base(book, table, "PivotField_Title")
    {
        SaveCommand = new RelayCommand(Save, () => CanDo && Name.Trim().Length > 0 && _made is not null);
        RemoveCommand = new RelayCommand(Remove, () => CanDo && _field is not null);
        InsertCommand = new RelayCommand(w => Insert((string)w!));
        _pause.Tick += (_, _) => TellWrong();
        Look();
    }

    public ICommand SaveCommand { get; }

    public ICommand RemoveCommand { get; }

    /// <summary>Puts the name of a column or a sign at the end of the formula.</summary>
    public ICommand InsertCommand { get; }

    public override ICommand? DefaultCommand => SaveCommand;

    private protected override void Read(PivotTable table)
    {
        _fields = Editor.PivotOwnFields(table);
        if (_field is not null && _fields.All(f => f.Name != _field))
        {
            (_field, _fresh) = (null, true);
        }
        var field = _field;
        _desk = Book.FindOut(() => Editor.PivotDeskOf(table, field));
        if (_fresh || _field is not null && _read == (_name, _formula))
        {
            // Also when it has changed behind the panel, by undo for example, and nothing has been typed here since.
            _fresh = false;
            var now = _fields.FirstOrDefault(f => f.Name == _field);
            _read = (_name, _formula) = (now?.Name ?? "", now?.Formula ?? "");
        }
        Try(true);
    }

    // ---- Which one ----

    public bool HasFields => _fields.Count > 0;

    public IReadOnlyList<Option<string?>> Fields => [new(null, Loc.Get("PivotField_New")), .. _fields.Select(f => new Option<string?>(f.Name, f.IsShown ? f.Name : Loc.F("PivotField_NotShown", f.Name)))];

    public Option<string?>? Field
    {
        get => Fields.FirstOrDefault(f => f.Value == _field);
        set
        {
            if (value is not null && value.Value != _field)
            {
                (_field, _fresh) = (value.Value, true);
                Problem = null;
                Look();
            }
        }
    }

    public bool IsField => _field is not null;

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value))
            {
                Problem = null;
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    // ---- The formula ----

    public string Formula
    {
        get => _formula;
        set
        {
            if (Set(ref _formula, value))
            {
                Problem = null;
                Try(false);
            }
        }
    }

    /// <summary>What there are buttons for: the columns with numbers.</summary>
    public IReadOnlyList<string> Columns => [.. (_desk?.Numbers ?? []).Take(MostButtons)];

    public IReadOnlyList<Option<string>> Signs => [new("+", Loc.Get("PivotField_Plus")), new("-", Loc.Get("PivotField_Minus")), new("*", Loc.Get("PivotField_Times")), new("/", Loc.Get("PivotField_Over"))];

    private void Insert(string what)
    {
        var text = Formula.TrimEnd();
        // A name that could be read as something else needs apostrophes; the formula of the name alone shows that.
        var word = what is "+" or "-" or "*" or "/" ? what : Quoted(what);
        Formula = text.Length == 0 ? word : text.EndsWith('(') ? text + word : text + " " + word;
    }

    private string Quoted(string name)
    {
        try
        {
            return _desk?.Try(name) is { } plain && _desk.Try("'" + name.Replace("'", "''", StringComparison.Ordinal) + "'") is var quoted && plain.Formula == quoted.Formula ? name : "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'";
        }
        catch (EditRefusedException)
        {
            return "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'";
        }
    }

    private string? _made;

    /// <summary>What the formula comes to for all rows of the list together.</summary>
    public string? Result { get; private set; }

    /// <summary>Why the formula cannot be worked out.</summary>
    public string? Wrong { get; private set; }

    public override void FieldLeft() => TellWrong();

    public override void Closed() => _pause.Stop();

    private void TellWrong()
    {
        _pause.Stop();
        if (Wrong != _wrong)
        {
            Wrong = _wrong;
            Raise(nameof(Wrong));
        }
    }

    /// <param name="atOnce">What is wrong is told at once: nobody is typing.</param>
    private void Try(bool atOnce)
    {
        _pause.Stop();
        (_made, Result, Wrong, _wrong) = (null, null, null, null);
        if (_desk is { } desk && Formula.Trim().Length > 0)
        {
            try
            {
                var (formula, total) = desk.Try(Formula);
                (_made, Result) = (formula, Loc.F("PivotField_Result", total.IsError ? Errors.Name(total.Error, Editor.Syntax.Hungarian) : CellWords.Short(Formats.NumberFormat.For(!total.IsNumber || Math.Abs(total.Number) >= 1e15 ? "General" : total.Number == Math.Floor(total.Number) ? "#,##0" : "#,##0.00####").Format(total, Book.Book.Culture, Book.Book.Date1904).Text, 60)));
            }
            catch (EditRefusedException e)
            {
                _wrong = Loc.F(e.Key, e.Args);
                Wrong = atOnce ? _wrong : null;
                if (!atOnce)
                {
                    _pause.Start();
                }
            }
        }
        Raise(nameof(Result));
        Raise(nameof(Wrong));
        CommandManager.InvalidateRequerySuggested();
    }

    public string SaveText => Loc.Get(_field is null ? "PivotField_Add" : "PivotField_Save");

    private void Save()
    {
        var (old, name, formula) = (_field, Name.Trim(), _made!);
        if (Do(t => Editor.SetPivotField(t, old, name, formula), Loc.F(old is null ? "PivotField_Added" : "PivotField_Saved", name)))
        {
            (_field, _fresh) = (null, true);
            Look();
        }
    }

    private void Remove()
    {
        var name = _field!;
        Do(t => Editor.RemovePivotField(t, name), Loc.F("PivotField_Removed", name));
    }
}
