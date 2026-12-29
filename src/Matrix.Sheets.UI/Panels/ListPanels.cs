// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A column of a list with a box to tick.</summary>
public sealed class ColumnTick(int column, string text, bool isOn, Action changed) : ObservableObject
{
    private bool _isOn = isOn;

    public int Column { get; } = column;

    public string Text { get; } = text;

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (Set(ref _isOn, value))
            {
                changed();
            }
        }
    }
}

/// <summary>
/// A panel about the list the active cell is in. It follows the user to another list, and what has been chosen stays as
/// long as the list has the same columns.
/// </summary>
public abstract class ListPanel : PanelViewModel
{
    private string _names = "";

    protected ListPanel(WorkbookViewModel book, string titleKey)
        : base(book, titleKey)
    {
        List = Find();
        _names = Names();
    }

    public ListPlace List { get; protected set; }

    /// <summary>The first thing is what has been found, not a field to fill in.</summary>
    public override bool StartsAtTop => true;

    protected Sheet Sheet => List.Sheet;

    public bool HasList => List.HasRows && List.Area.Rows > 1 && (TakesOneColumn || List.Area.Cols > 1) && Editor.Book.Calculator.ValuesIn(Sheet, List.Data).Any();

    public bool HasNoList => !HasList;

    public string AreaText => Loc.F("List_Area", A1.Range(List.Area));

    /// <summary>The panel can do something with fewer than two columns, too.</summary>
    protected virtual bool TakesOneColumn => true;

    /// <summary>The columns of the list, by their names.</summary>
    protected IReadOnlyList<Option<int>> AllColumns => [.. Enumerable.Range(0, Math.Min(List.Area.Cols, 200)).Select(i => new Option<int>(i, NameOf(i)))];

    private string NameOf(int column) => List.Header && Editor.Shown(Sheet, List.Area.Row1, List.Area.Col1 + column).ReplaceLineEndings(" ").Trim() is { Length: > 0 } name ? name : Loc.F("Column_Name", A1.Col(List.Area.Col1 + column));

    private string Names() => string.Join('\t', AllColumns.Select(c => c.Text).Prepend(List.Header ? "1" : "0").Prepend(A1.Col(List.Area.Col1)));

    /// <summary>
    /// The list around the active cell. When more than that is selected (there are empty rows in the list), the selection is
    /// the list; a part of it is not, for its rows would be torn apart.
    /// </summary>
    protected virtual ListPlace Find() => ListHere(Book);

    internal static ListPlace ListHere(WorkbookViewModel book)
    {
        var a = book.Place.Area;
        var around = book.Editor.ListAt(book.Sheet, Area.Of(book.Place.Active.Row, book.Place.Active.Col));
        return a.Cols > 1 && a.Rows > 1 && !book.IsMerged && a.Contains(around.Area) ? book.Editor.ListAt(book.Sheet, a) : around;
    }

    /// <summary>The choices are to be made anew: another list, or other columns in it.</summary>
    protected abstract void Reset();

    /// <summary>The columns are the same, but what they are called is not.</summary>
    protected virtual void Rename()
    {
    }

    /// <summary>The list is the same, what is in it may not be.</summary>
    protected abstract void Refresh();

    private void Look()
    {
        if (!Book.IsWorksheet)
        {
            return;
        }
        var before = List;
        List = Find();
        var names = Names();
        var (a, b) = (before.Area, List.Area);
        if (before.Sheet != Sheet || a.Col1 != b.Col1 || a.Cols != b.Cols || before.Header != List.Header || names != _names && a.Row1 != b.Row1)
        {
            Reset();
        }
        else if (names != _names)
        {
            Rename();
        }
        _names = names;
        Refresh();
        RaiseAll();
    }

    public override void PlaceChanged()
    {
        // Going about in the same list changes nothing, unless more than it is selected.
        var (at, a) = (Book.Place.Active, Book.Place.Area);
        if (Book.IsWorksheet && (Book.Sheet != Sheet || !List.Area.Contains(at.Row, at.Col) || a != List.Area && a.Contains(List.Area)))
        {
            Look();
        }
    }

    public override void ContentChanged() => Look();

    public override void SheetChanged()
    {
        if (Book.IsWorksheet)
        {
            Look();
        }
        else
        {
            Book.ClosePanel();
        }
    }

    public override void LanguageChanged()
    {
        _names = Names();
        Rename();
        Refresh();
        RaiseAll();
    }

    /// <summary>What has just been typed counts too; false when it cannot be entered.</summary>
    protected bool IsUpToDate()
    {
        if (!Book.FinishTyping())
        {
            return false;
        }
        ContentChanged();
        return true;
    }
}

/// <summary>What a list is grouped by, for the panels that ask for it.</summary>
public abstract class GroupingPanel : ListPanel
{
    private int _group;

    protected GroupingPanel(WorkbookViewModel book, string titleKey)
        : base(book, titleKey)
    {
    }

    protected GroupUnit Unit { get; set; }

    public IReadOnlyList<Option<int>> Groups => AllColumns;

    public Option<int>? Group
    {
        get => AllColumns.FirstOrDefault(c => c.Value == _group);
        set
        {
            if (value is not null && value.Value != _group)
            {
                _group = value.Value;
                Unit = HasUnits ? GroupUnit.Month : GroupUnit.Value;
                GroupChanged();
                Refresh();
                RaiseAll();
            }
        }
    }

    protected int GroupColumn
    {
        get => _group;
        set
        {
            _group = value;
            Unit = HasUnits ? GroupUnit.Month : GroupUnit.Value;
        }
    }

    protected virtual void GroupChanged()
    {
    }

    /// <summary>The column holds days: they can be taken by month or by year.</summary>
    public bool HasUnits => _group < List.Area.Cols && Editor.HoldsDates(List, _group);

    public IReadOnlyList<Option<GroupUnit>> Units => [new(GroupUnit.Month, Loc.Get("List_ByMonth")), new(GroupUnit.Year, Loc.Get("List_ByYear")), new(GroupUnit.Value, Loc.Get("List_ByDay"))];

    public Option<GroupUnit>? ChosenUnit
    {
        get => Units.FirstOrDefault(u => u.Value == Unit);
        set
        {
            if (value is not null && value.Value != Unit)
            {
                Unit = value.Value;
                Refresh();
                RaiseAll();
            }
        }
    }
}

/// <summary>A line of the result, as it is read.</summary>
public sealed record SummaryLine(string Name, string Result);

/// <summary>What is selected, added up; and how much there is in each category.</summary>
public sealed class SummaryPanel : GroupingPanel
{
    public override bool WorksTogether => true;

    private const int MostShown = 200;

    private int _value = -1;
    private TotalKind _kind = TotalKind.Sum;

    public SummaryPanel(WorkbookViewModel book)
        : base(book, "Summary_Title")
    {
        ToSheetCommand = new RelayCommand(ToSheet, () => HasList && Lines.Count > 0);
        PivotCommand = book.PivotCommand;
        GatherCommand = book.GatherCommand;
        Reset();
        Refresh();
    }

    public override bool ShowsTop => true;

    /// <summary>The totals are those of the selection, but the categories are those of the whole list.</summary>
    protected override ListPlace Find() => Editor.ListAt(Book.Sheet, Area.Of(Book.Place.Active.Row, Book.Place.Active.Col));

    public ICommand ToSheetCommand { get; }

    /// <summary>For more than one category, or for what this panel does not work out.</summary>
    public ICommand PivotCommand { get; }

    /// <summary>For what stands on several sheets.</summary>
    public ICommand GatherCommand { get; }

    /// <summary>Sum, average, count…, of the selected cells; of a single cell those of its column in the list.</summary>
    public IReadOnlyList<SummaryLine> Totals { get; private set; } = [];

    public string TotalsOf { get; private set; } = "";

    public IReadOnlyList<SummaryLine> Lines { get; private set; } = [];

    public string? More { get; private set; }

    public override void PlaceChanged()
    {
        base.PlaceChanged();
        Total();
        RaiseAll();
    }

    protected override void Reset()
    {
        GroupColumn = Editor.GroupColumnOf(List);
        var numbers = Editor.NumberColumnsOf(List);
        var active = Book.Place.Active.Col - List.Area.Col1;
        _value = numbers.Contains(active) && active != GroupColumn ? active : numbers.Where(c => c != GroupColumn).DefaultIfEmpty(-1).First();
    }

    protected override void GroupChanged() => _value = _value == GroupColumn ? -1 : _value;

    public IReadOnlyList<Option<int>> Values => [new(-1, Loc.Get("Summary_Rows")), .. AllColumns.Where(c => c.Value != GroupColumn && Editor.HoldsNumbers(List, c.Value))];

    public Option<int>? Value
    {
        get => Values.FirstOrDefault(v => v.Value == _value);
        set
        {
            if (value is not null && value.Value != _value)
            {
                _value = value.Value;
                Refresh();
                RaiseAll();
            }
        }
    }

    public bool HasValue => _value >= 0;

    public bool IsAverage
    {
        get => _kind == TotalKind.Average;
        set
        {
            _kind = value ? TotalKind.Average : TotalKind.Sum;
            Refresh();
            RaiseAll();
        }
    }

    private SummaryPlan Plan => new(GroupColumn, HasUnits ? Unit : GroupUnit.Value, _value < 0 ? null : _value, _value < 0 ? TotalKind.Count : _kind);

    private void Total()
    {
        var areas = Book.Place.Areas;
        if (areas.Count == 1 && Book.Place.Area.Count <= 1 && HasList && _value >= 0)
        {
            areas = [List.Column(_value)];
        }
        var sheet = Book.Sheet;
        if (Book.FindOut(() => Editor.TotalsOf(sheet, areas)) is not { } t)
        {
            return;
        }
        TotalsOf = Loc.F("Summary_Of", string.Join(", ", areas.Take(3).Select(a => A1.Range(a))) + (areas.Count > 3 ? ", …" : ""));
        var format = Format(areas[0]);
        Totals = t.Filled == 0 ? [] : t.Numbers == 0 ? [new(Loc.Get("Summary_Count"), t.Filled.ToString("#,##0", Book.Book.Culture))] :
        [
            new(Loc.Get("Summary_Sum"), Said(t.Sum, format)), new(Loc.Get("Summary_Average"), Said(t.Average, format)), new(Loc.Get("Summary_Count"), t.Filled.ToString("#,##0", Book.Book.Culture)),
            new(Loc.Get("Summary_MinMax"), Said(t.Min, format) + " – " + Said(t.Max, format)),
        ];
    }

    private string Format(Area area)
    {
        foreach (var (row, col, v) in Editor.Book.Calculator.ValuesIn(Book.Sheet, area))
        {
            if (v.IsNumber)
            {
                return Editor.Book.Styles[Book.Sheet.StyleAt(row, col)].Format;
            }
        }
        return "General";
    }

    private string Said(double x, string format)
    {
        var f = NumberFormat.For(format);
        var y = Math.Abs(x) < 1e9 ? Math.Round(x, 12) : x;
        return f.IsText || f.IsGeneral || f.IsDate ? y.ToString("#,##0.####", Book.Book.Culture) : f.Format(y, Book.Book.Culture).Text.Trim();
    }

    protected override void Refresh()
    {
        Total();
        var (list, plan) = (List, Plan);
        var rows = HasList && GroupColumn < List.Area.Cols && _value < List.Area.Cols ? Book.FindOut(() => Editor.Summarize(list, plan)) ?? [] : [];
        var format = _value < 0 || rows.Count == 0 ? "#,##0" : Format(List.Column(_value));
        Lines = [.. rows.Take(MostShown).Select(r => new SummaryLine(r.Name, Said(r.Result, format)))];
        More = rows.Count > MostShown ? Loc.F("Summary_More", rows.Count - MostShown) : null;
    }

    private void ToSheet()
    {
        Sheet? made = null;
        if (IsUpToDate() && Lines.Count > 0 && Book.Do(() => made = Editor.AddSummary(List, Plan, Loc.Get("Summary_Sheet"))))
        {
            Book.ClosePanel();
            Book.Show(made!);
            Book.Shell.ShowToast(Loc.Get("Summary_Done"));
        }
    }
}

/// <summary>Subtotals: a row under every group of a list.</summary>
public sealed class SubtotalPanel : GroupingPanel
{
    private TotalKind _kind = TotalKind.Sum;
    private (Sheet Sheet, CellPos At)? _doubled;

    public SubtotalPanel(WorkbookViewModel book)
        : base(book, "Subtotal_Title")
    {
        AddCommand = new RelayCommand(Add, () => CanAdd && Columns.Any(c => c.IsOn));
        RemoveCommand = new RelayCommand(Remove, () => HasSubtotals);
        PlainCommand = new RelayCommand(MakePlain);
        SummaryCommand = new RelayCommand(() => Book.Open(new SummaryPanel(Book)));
        Reset();
        Refresh();
    }

    public ICommand AddCommand { get; }

    public ICommand RemoveCommand { get; }

    /// <summary>In a table there can be no subtotals: it may become a plain list, or be summed up elsewhere.</summary>
    public ICommand PlainCommand { get; }

    public ICommand SummaryCommand { get; }

    public override ICommand? DefaultCommand => AddCommand;

    protected override bool TakesOneColumn => false;

    private TableInfo? Table => Editor.Book.Tables.FirstOrDefault(t => t.Sheet == Sheet && t.Area.Overlaps(List.Area));

    public bool IsTable => HasList && Table is not null;

    public bool CanAdd => HasList && Table is null;

    public bool HasSubtotals { get; private set; }

    public string AddText => Loc.Get(HasSubtotals ? "Subtotal_Change" : "Subtotal_Add");

    /// <summary>The rows are not in the order of the groups yet: they will be sorted.</summary>
    public bool WillSort { get; private set; }

    public IReadOnlyList<ColumnTick> Columns { get; private set; } = [];

    public IReadOnlyList<Option<TotalKind>> Kinds => [.. Editor.SubtotalKinds.Select(k => new Option<TotalKind>(k, Loc.Get("Total_" + k)))];

    public Option<TotalKind>? Kind
    {
        get => Kinds.FirstOrDefault(k => k.Value == _kind);
        set
        {
            if (value is not null && value.Value != _kind)
            {
                _kind = value.Value;
                RaiseAll();
            }
        }
    }

    /// <summary>A formula that counts everything twice since the subtotals are there.</summary>
    public string? Doubled => _doubled is { } d && HasSubtotals && Editor.Book.Sheets.Contains(d.Sheet) ? Loc.F("Subtotal_Doubled", d.Sheet == Sheet ? d.At.ToString() : Printer.SheetPrefix(new SheetSpec(d.Sheet.Name)) + d.At) : null;

    protected override void Reset()
    {
        _doubled = null;
        GroupColumn = Editor.GroupColumnOf(List);
        ShowColumns(Editor.NumberColumnsOf(List));
    }

    protected override void GroupChanged() => Rename();

    protected override void Rename() => ShowColumns([.. Columns.Where(c => c.IsOn).Select(c => c.Column)]);

    private void ShowColumns(IReadOnlyList<int> on) => Columns = [.. AllColumns.Where(c => c.Value != GroupColumn).Select(c => new ColumnTick(c.Value, c.Text, on.Contains(c.Value), CommandManager.InvalidateRequerySuggested))];

    protected override void Refresh()
    {
        var (list, column, unit) = (List, GroupColumn, HasUnits ? Unit : GroupUnit.Value);
        HasSubtotals = HasList && Book.FindOut(() => Editor.SubtotalRows(list).Count > 0);
        WillSort = CanAdd && column < list.Area.Cols && Book.FindOut(() => !Editor.IsGrouped(list, column, unit));
    }

    private void Add()
    {
        if (!IsUpToDate() || !CanAdd)
        {
            return;
        }
        SubtotalResult? result = null;
        var plan = new SubtotalPlan(GroupColumn, _kind, [.. Columns.Where(c => c.IsOn).Select(c => c.Column)]) { Unit = HasUnits ? Unit : GroupUnit.Value };
        if (Book.Do(() => result = Editor.AddSubtotals(List, plan)))
        {
            List = result!.List;
            _doubled = result.Doubled;
            Book.Place.Select(List.Area);
            Refresh();
            RaiseAll();
            Book.Shell.ShowToast(Loc.F("Subtotal_Done", result.Groups));
        }
    }

    private void Remove()
    {
        ListPlace? left = null;
        if (IsUpToDate() && Book.Do(() => left = Editor.RemoveSubtotals(List)))
        {
            List = left!;
            _doubled = null;
            Book.Place.Select(List.Area);
            Refresh();
            RaiseAll();
        }
    }

    private void MakePlain()
    {
        if (Table is { } t && Book.Do(() => Editor.MakePlain(t, keepLook: true)))
        {
            Refresh();
            RaiseAll();
        }
    }
}

/// <summary>Rows that say something again.</summary>
public sealed class RepeatsPanel : ListPanel
{
    private Repeats? _found;
    private HashSet<int> _extra = [];

    public RepeatsPanel(WorkbookViewModel book)
        : base(book, "Repeats_Title")
    {
        NextCommand = new RelayCommand(Next, () => _extra.Count > 0);
        RemoveCommand = new RelayCommand(Remove, () => _extra.Count > 0);
        CopyCommand = new RelayCommand(Copy, () => _extra.Count > 0);
        AllCommand = new RelayCommand(on => Tick((bool)on!));
        Reset();
        // A selected column is the one to look at.
        if (book.Place.Area is { Cols: 1, Rows: > 1 } a && !book.IsMerged && List.Area.Cols > 1 && a.Col1 - List.Area.Col1 is >= 0 and var c && c < Columns.Count)
        {
            ShowColumns([c]);
        }
        Refresh();
    }

    public ICommand NextCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand CopyCommand { get; }

    public ICommand AllCommand { get; }

    public override ICommand? DefaultCommand => NextCommand;

    public IReadOnlyList<ColumnTick> Columns { get; private set; } = [];

    public string Result { get; private set; } = "";

    public bool HasRepeats => _extra.Count > 0;

    protected override void Reset() => ShowColumns([.. Enumerable.Range(0, List.Area.Cols)]);

    protected override void Rename() => ShowColumns([.. Columns.Where(c => c.IsOn).Select(c => c.Column)]);

    private void ShowColumns(IReadOnlyList<int> on) => Columns = [.. AllColumns.Select(c => new ColumnTick(c.Value, c.Text, on.Contains(c.Value), Changed))];

    private void Changed()
    {
        Refresh();
        RaiseAll();
        Book.SheetView.Grid.RedrawOverlay();
    }

    private void Tick(bool on)
    {
        ShowColumns(on ? [.. Columns.Select(c => c.Column)] : []);
        Changed();
    }

    protected override void Refresh()
    {
        int[] columns = [.. Columns.Where(c => c.IsOn).Select(c => c.Column)];
        // Every box ticked means every column, also of a list too wide for the panel.
        var (list, wanted) = (List, columns.Length == Columns.Count ? [] : columns);
        (_found, _extra) = !HasList || columns.Length == 0 ? (null, []) : Book.FindOut(() => Editor.FindRepeats(list, wanted) is var all ? (all, all.Extra.ToHashSet()) : default) is ({ } found, { } extra) ? (found, extra) : ((Repeats?)null, []);
        Result = !HasList ? "" : columns.Length == 0 ? Loc.Get("Repeats_NoColumn") : _extra.Count == 0 ? Loc.Get("Repeats_None") : Loc.F("Repeats_Found", _extra.Count);
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>The repeated rows are framed on the sheet, in the columns looked at; only those near what is seen are told.</summary>
    public IEnumerable<(int Row, int Col)> MarkedOn(Sheet sheet)
    {
        if (sheet != Sheet || _found is not { } f)
        {
            return [];
        }
        var rows = f.Extra;
        int From(int top)
        {
            int low = 0, high = rows.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                (low, high) = rows[middle] < top ? (middle + 1, high) : (low, middle);
            }
            return low;
        }
        // What is frozen, and what is seen in every part of a window that is cut.
        int[] tops = sheet.Cut is { Down: > 0 } ? [Book.Place.First(true, 0), Book.Place.First(true, 1)] : [Book.Place.Top];
        return rows.Skip(From(sheet.FrozenFrom.Row)).TakeWhile(r => r < sheet.FrozenFrom.Row + sheet.FrozenRows).Concat(tops.SelectMany(t => rows.Skip(From(t)).Take(500))).Distinct().SelectMany(r => f.Columns.Take(100).Select(c => (r, List.Area.Col1 + c)));
    }

    private void Next()
    {
        if (IsUpToDate() && _extra.Count > 0 && _found is { } f)
        {
            var row = f.Extra.Where(r => r > Book.Place.Active.Row).DefaultIfEmpty(f.Extra[0]).First();
            Book.GoTo(Sheet, Area.Of(row, List.Area.Col1 + f.Columns[0]));
        }
    }

    private void Remove()
    {
        var gone = 0;
        if (IsUpToDate() && _found is { } f && Book.Do(() => gone = Editor.RemoveRepeats(f)))
        {
            Book.Place.Go(List.Area.Row1, List.Area.Col1);
            ContentChanged();
            Book.Shell.ShowToast(Loc.F("Repeats_Gone", gone));
        }
    }

    private void Copy()
    {
        Sheet? made = null;
        if (IsUpToDate() && _found is { } f && Book.Do(() => made = Editor.CopyWithoutRepeats(f, Loc.Get("Repeats_Sheet"))))
        {
            Book.Show(made!);
            Book.Shell.ShowToast(Loc.Get("Repeats_Copied"));
        }
    }
}

/// <summary>The parts of a text, as the preview shows them.</summary>
public sealed record SplitLine(IReadOnlyList<string> Parts);

/// <summary>Taking the texts of a column apart.</summary>
public sealed class SplitPanel : PanelViewModel
{
    private const int MostShown = 4;

    private readonly Sheet _sheet;
    private Area _column;
    private ListPlace _list;
    private bool _space;
    private bool _comma;
    private bool _semicolon;
    private bool _tab;
    private string _other = "";
    private bool _firstOnly;

    public SplitPanel(WorkbookViewModel book)
        : base(book, "Split_Title")
    {
        _sheet = book.Sheet;
        (_list, _column) = Editor.SplitColumnFor(_sheet, book.Place.Area);
        SplitCommand = new RelayCommand(Split, () => Preview?.Columns > 1);
        Guess();
        Refresh();
    }

    public ICommand SplitCommand { get; }

    public override bool StartsAtTop => true;

    public override bool ShowsTop => true;

    public override ICommand? DefaultCommand => SplitCommand;

    private SplitResult? Preview { get; set; }

    public string Where => Loc.F("Split_Column", Editor.ColumnName(_list, _column.Col1 - _list.Area.Col1), A1.Range(_column));

    public bool Space
    {
        get => _space;
        set => Change(ref _space, value);
    }

    public bool Comma
    {
        get => _comma;
        set => Change(ref _comma, value);
    }

    public bool Semicolon
    {
        get => _semicolon;
        set => Change(ref _semicolon, value);
    }

    public bool Tab
    {
        get => _tab;
        set => Change(ref _tab, value);
    }

    public string Other
    {
        get => _other;
        set => Change(ref _other, value);
    }

    public bool FirstOnly
    {
        get => _firstOnly;
        set => Change(ref _firstOnly, value);
    }

    private void Change<TValue>(ref TValue field, TValue value)
    {
        if (!EqualityComparer<TValue>.Default.Equals(field, value))
        {
            field = value;
            Refresh();
        }
    }

    private SplitPlan Plan => new() { Marks = (_space ? " " : "") + (_comma ? "," : "") + (_semicolon ? ";" : "") + (_tab ? "\t" : ""), Other = _other, FirstOnly = _firstOnly, Merge = _space };

    /// <summary>The first few rows, taken apart.</summary>
    public IReadOnlyList<SplitLine> Lines { get; private set; } = [];

    public string Result { get; private set; } = "";

    public bool WillInsert { get; private set; }

    /// <summary>The mark most of the texts have; a space only when there is nothing better.</summary>
    private void Guess()
    {
        var texts = Enumerable.Range(_column.Row1, Math.Min(200, _column.Rows)).Select(r => Editor.Shown(_sheet, r, _column.Col1)).Where(t => t.Trim().Length > 0).ToList();
        bool Most(char mark) => texts.Count(t => t.Trim().Contains(mark)) * 2 > texts.Count;
        (_semicolon, _tab) = (Most(';'), Most('\t'));
        _comma = !_semicolon && !_tab && Most(',');
        _space = !_semicolon && !_tab && !_comma;
    }

    private void Refresh()
    {
        var (list, column, plan) = (_list, _column, Plan);
        Preview = Book.IsWorksheet && column.Rows > 0 ? Book.FindOut(() => Editor.PreviewSplit(list, column, plan)) : null;
        Lines = Preview is null ? [] : [.. Preview.Rows.Where(r => r.Count > 0).Take(MostShown).Select(r => new SplitLine(r))];
        Result = Preview is not { Columns: > 1 } p ? Loc.Get("Split_Nothing") : Loc.F("Split_Parts", p.Columns);
        WillInsert = Preview is { Columns: > 1, IsFree: false };
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
    }

    private void Find(bool again)
    {
        var (list, column) = Editor.SplitColumnFor(_sheet, Book.Place.Area);
        if (again || column != _column)
        {
            (_list, _column) = (list, column);
            Refresh();
        }
    }

    public override void PlaceChanged()
    {
        if (Book.Sheet == _sheet)
        {
            Find(again: false);
        }
    }

    public override void ContentChanged()
    {
        if (Book.Sheet == _sheet)
        {
            Find(again: true);
        }
    }

    public override void SheetChanged() => Book.ClosePanel();

    public override void LanguageChanged() => Refresh();

    private void Split()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        Find(again: true);
        Area? done = null;
        if (Book.Do(() => done = Editor.SplitText(_list, _column, Plan, insert: true)))
        {
            Book.Place.Select(done!.Value);
            Book.Shell.ShowToast(Loc.Get("Split_Done"));
            Book.ClosePanel();
        }
    }
}
