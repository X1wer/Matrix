// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.UI.Panels;

/// <summary>
/// What a pivot table shows, and with it its charts: a field, and a box for each of its items. Every tick is seen at once. It opens from the buttons on a chart, and keeps to its table whatever is selected meanwhile.
/// </summary>
public sealed class PivotChoicePanel : PanelViewModel
{
    /// <summary>With more items than this there is a field to search them.</summary>
    private const int Many = 12;

    private readonly Sheet _sheet;
    private readonly string _part;
    private readonly (Sheet Sheet, int Index, string Name)? _from;
    private string? _field;
    private string _search = "";
    private bool _busy, _isListing;
    private long _seen = -1;
    private IReadOnlyList<PivotChoice> _all = [];

    /// <param name="field">The field to begin with; null for the first one.</param>
    /// <param name="from">The chart it was opened from; it leads back there.</param>
    public PivotChoicePanel(WorkbookViewModel book, PivotTable table, string? field, PictureInfo? from)
        : base(book, "Lever_Title")
    {
        (_sheet, _part, _field, _from) = (table.Sheet, table.Part, field, from is null ? null : (book.Sheet, from.Drawing.Index, from.Name));
        AllCommand = new RelayCommand(on => TickAll((bool)on!));
        ClearCommand = new RelayCommand(() => Choose([]), () => _all.Any(c => c.Hidden));
        BackCommand = new RelayCommand(Back, () => CanGoBack);
        TableCommand = new RelayCommand(OpenTable);
        Look();
    }

    public ICommand AllCommand { get; }

    /// <summary>Shows everything of the field again.</summary>
    public ICommand ClearCommand { get; }

    /// <summary>Back to the panel of the chart.</summary>
    public ICommand BackCommand { get; }

    /// <summary>To the panel with everything about the table.</summary>
    public ICommand TableCommand { get; }

    public override bool StartsAtTop => true;

    /// <summary>Every choice counts at once.</summary>
    public override bool IsEntered => true;

    /// <summary>The chart it was opened from, as long as it is there.</summary>
    private PictureInfo? Chart => _from is { } f && Book.Book.Sheets.Contains(f.Sheet) ? Book.PicturesOf(f.Sheet).FirstOrDefault(p => p.Chart is not null && p.Drawing.Index == f.Index && p.Name == f.Name) : null;

    public bool CanGoBack => Chart is not null;

    private void Back()
    {
        if (Chart is { } chart && _from is { } f)
        {
            if (Book.Sheet != f.Sheet)
            {
                Book.Show(f.Sheet);
            }
            if (f.Sheet.IsWorksheet)
            {
                Book.ChoosePicture(chart);
            }
            Book.EditChartCommand.Execute(null);
        }
    }

    private PivotTable? Table => Book.Book.Sheets.Contains(_sheet) ? _sheet.Pivots.All.FirstOrDefault(p => p.Part == _part) : null;

    public string TableText => Table is { } t ? Loc.F("Pivot_PartOf", t.Sheet.Name, A1.Range(t.Full)) : "";

    // ---- Which field ----

    public IReadOnlyList<Option<string>> Fields { get; private set; } = [];

    public bool HasFields => Fields.Count > 1;

    public Option<string>? Field
    {
        get => _isListing ? null : Fields.FirstOrDefault(f => f.Value == _field);
        set
        {
            if (value is not null && value.Value != _field)
            {
                (_field, _search) = (value.Value, "");
                Look();
            }
        }
    }

    // ---- Its items ----

    public IReadOnlyList<ColumnTick> Items { get; private set; } = [];

    public bool CanSearch => _all.Count > Many;

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
            {
                Show();
            }
        }
    }

    public string? NothingFound => Items.Count == 0 && _all.Count > 0 ? Loc.Get("Lever_NothingFound") : null;

    /// <summary>How much of the field is shown, in words.</summary>
    public string State => _all.Count == 0 ? "" : _all.All(c => !c.Hidden) ? Loc.F("Lever_AllShown", _all.Count) : Loc.F("Lever_Shown", _all.Count(c => !c.Hidden), _all.Count);

    /// <summary>A condition set somewhere else leaves out more than is ticked here.</summary>
    public string? Condition { get; private set; }

    public string? Problem { get; private set; }

    private void Look()
    {
        _seen = Book.Book.History.Position;
        if (Table is not { } table)
        {
            Book.ClosePanel();
            return;
        }
        (Problem, Condition) = (null, null);
        try
        {
            var levers = Book.FindOut(() => table.IsUnderstood ? Editor.LeversOf(table) : throw Editor.PivotProblem(table) ?? new EditRefusedException("pivot.cannot.items")) ?? [];
            _field = levers.Any(l => l.Field == _field) ? _field : levers.Count > 0 ? levers[0].Field : null;
            Fields = [.. levers.Select(l => new Option<string>(l.Field, l.Field + (l.IsFiltered ? " " + Loc.Get("Pivot_Filtered") : "")))];
            Condition = levers.Any(l => l.Field == _field && l.HasCondition) ? Loc.Get("Lever_AlsoCondition") : null;
            _all = _field is { } field ? Book.FindOut(() => Editor.ItemsOf(table, field)) ?? [] : [];
        }
        catch (EditRefusedException e)
        {
            (Problem, _all, Fields) = (Loc.F(e.Key, e.Args), [], []);
        }
        Show();
    }

    private void Show()
    {
        var words = _search.Trim();
        var shown = _all.Select((c, i) => (Choice: c, At: i)).Where(c => words.Length == 0 || Book.Book.Culture.CompareInfo.IndexOf(c.Choice.Name, words, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0).ToList();
        // The same boxes stay as long as they stand for the same things, so the keyboard stays where it is.
        if (!Items.Select(i => (i.Column, i.Text)).SequenceEqual(shown.Select(c => (c.At, c.Choice.Name))))
        {
            Items = [.. shown.Select(c => new ColumnTick(c.At, c.Choice.Name, !c.Choice.Hidden, Ticked))];
        }
        else
        {
            _busy = true;
            foreach (var (item, choice) in Items.Zip(shown))
            {
                item.IsOn = !choice.Choice.Hidden;
            }
            _busy = false;
        }
        // A box that gets another list forgets what was chosen in it; asked for in between, it would not take the same answer again.
        _isListing = true;
        Raise(nameof(Fields));
        Raise(nameof(Field));
        _isListing = false;
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
    }

    private void Ticked()
    {
        if (_busy)
        {
            return;
        }
        // Those the search does not show stay as they are.
        var hidden = _all.Where(c => c.Hidden).Select(c => c.Place).ToHashSet();
        foreach (var i in Items)
        {
            if (i.IsOn)
            {
                hidden.Remove(_all[i.Column].Place);
            }
            else
            {
                hidden.Add(_all[i.Column].Place);
            }
        }
        if (_all.All(c => hidden.Contains(c.Place)))
        {
            // Until one is ticked again nothing happens.
            Problem = Loc.Get("Pivot_TickOne");
            Raise(nameof(Problem));
            return;
        }
        Choose(hidden);
    }

    private void TickAll(bool on)
    {
        _busy = true;
        foreach (var i in Items)
        {
            i.IsOn = on;
        }
        _busy = false;
        Ticked();
    }

    private void Choose(IReadOnlyCollection<int> hidden)
    {
        if (Table is not { } table || _field is not { } field)
        {
            return;
        }
        PivotDone? done = null;
        _busy = true;
        if (Book.Do(() => done = Editor.ChoosePivotAt(table, field, hidden)))
        {
            Book.AfterPivot(done!);
        }
        _busy = false;
        Look();
    }

    private void OpenTable()
    {
        if (Table is { } table)
        {
            Book.OpenTable(table);
        }
    }

    public override void ContentChanged()
    {
        if (!_busy && Book.Book.History.Position != _seen)
        {
            Look();
        }
    }

    public override void PlaceChanged()
    {
    }

    public override void SheetChanged()
    {
        // The chart may lie on another sheet than its table; when the user goes on to a third one, this is no longer what they are about.
        if (Table is not { } table || Book.Sheet != _sheet && !Editor.ChartsOf(table).Any(c => c.Sheet == Book.Sheet))
        {
            Book.ClosePanel();
        }
    }

    public override void LanguageChanged() => Look();
}
