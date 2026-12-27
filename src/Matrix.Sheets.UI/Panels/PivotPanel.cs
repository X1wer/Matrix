// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.UI.Panels;

/// <summary>How days or numbers are put together.</summary>
public readonly record struct PivotWay(PivotUnit? Unit, double Step = 0);

/// <summary>Where a new pivot table goes; without a sheet a new one is made.</summary>
public readonly record struct PivotGoal(Sheet? Sheet, CellPos Cell, bool IsBeside = false);

/// <summary>A column a pivot table is arranged by, with how days are put together.</summary>
public sealed class PivotByLine : ObservableObject
{
    private readonly PivotPanel _panel;
    private readonly bool _across;
    private readonly int _index;

    internal PivotByLine(PivotPanel panel, bool across, int index)
    {
        (_panel, _across, _index) = (panel, across, index);
        RemoveCommand = new RelayCommand(() => panel.PutBy(across, index, null), () => CanRemove);
    }

    private PivotBy? By => _panel.By(_across, _index);

    public ICommand RemoveCommand { get; }

    public string Label => Loc.Get(_across ? _index == 0 ? "Pivot_Across" : "Pivot_AcrossWithin" : _index == 0 ? "Pivot_By" : "Pivot_Within");

    public string RemoveLabel => Loc.F("Pivot_Remove", Column?.Text ?? "");

    /// <summary>The first line down must be there; the one across says so itself when there is none.</summary>
    public bool CanRemove => _index > 0;

    public IReadOnlyList<Option<int>> Columns => [.. _across && _index == 0 ? [new Option<int>(-1, Loc.Get("Pivot_NoColumn"))] : (Option<int>[])[], .. _panel.Names];

    public Option<int>? Column
    {
        get => Columns.FirstOrDefault(c => c.Value == (By?.Column ?? -1));
        set
        {
            if (value is not null && value.Value != (By?.Column ?? -1))
            {
                _panel.PutBy(_across, _index, value.Value < 0 ? null : value.Value);
            }
        }
    }

    private bool IsOfDays => By is { } by && _panel.HoldsDates(by.Column);

    public bool HasUnits => IsOfDays || By is { } by && _panel.StepsOf(by.Column).Count > 0;

    /// <summary>How days or numbers are put together: the unit and, for ranges, how much belongs to one.</summary>
    public IReadOnlyList<Option<PivotWay>> Units
    {
        get
        {
            if (By is not { } by || !HasUnits)
            {
                return [];
            }
            if (IsOfDays)
            {
                return [new(new(PivotUnit.Months), Loc.Get("List_ByMonth")), new(new(PivotUnit.Quarters), Loc.Get("Pivot_ByQuarter")), new(new(PivotUnit.Years), Loc.Get("List_ByYear")), new(new(PivotUnit.Days, 7), Loc.Get("Pivot_ByWeek")), new(new(null), Loc.Get("List_ByDay"))];
            }
            // The ranges a table from Excel has are offered, too.
            var steps = _panel.StepsOf(by.Column);
            return [new(new(null), Loc.Get("Pivot_EachNumber")), .. steps.Concat(by.Unit == PivotUnit.Ranges ? [by.Step] : []).Distinct().Order().Select(s => new Option<PivotWay>(new(PivotUnit.Ranges, s), Loc.F("Pivot_ByRange", s)))];
        }
    }

    public string UnitLabel => Loc.Get(IsOfDays ? "List_Unit" : "Pivot_RangeLabel");

    public Option<PivotWay>? Unit
    {
        get => HasUnits ? Units.FirstOrDefault(u => u.Value == new PivotWay(By!.Unit, By.Step)) : null;
        set
        {
            if (value is not null && By is { } by && value.Value != new PivotWay(by.Unit, by.Step))
            {
                _panel.PutUnit(_across, _index, value.Value);
            }
        }
    }

    internal void Refresh() => RaiseAll();
}

/// <summary>What a pivot table works out, and from which column.</summary>
public sealed class PivotValueLine : ObservableObject
{
    private readonly PivotPanel _panel;
    private readonly int _index;

    internal PivotValueLine(PivotPanel panel, int index)
    {
        (_panel, _index) = (panel, index);
        RemoveCommand = new RelayCommand(() => panel.PutValue(index, null), () => CanRemove);
    }

    private PivotAsk? Ask => _panel.Ask(_index);

    public ICommand RemoveCommand { get; }

    public string RemoveLabel => Loc.F("Pivot_Remove", (Function?.Text + " – " + Column?.Text).Trim(' ', '–'));

    public bool CanRemove => _panel.Plan.Values.Count > 1;

    public IReadOnlyList<Option<int>> Columns => _panel.Names;

    public Option<int>? Column
    {
        get => Columns.FirstOrDefault(c => c.Value == Ask?.Column);
        set
        {
            if (value is not null && Ask is { } ask && value.Value != ask.Column)
            {
                // Texts can only be counted; whoever goes from texts to numbers wants their sum.
                bool now = _panel.HoldsNumbers(value.Value), before = _panel.HoldsNumbers(ask.Column);
                _panel.PutValue(_index, new PivotAsk(value.Value, !now ? PivotFunction.Count : !before && ask.Function == PivotFunction.Count ? PivotFunction.Sum : ask.Function, ask.Show));
            }
        }
    }

    public IReadOnlyList<Option<PivotFunction>> Functions
    {
        get
        {
            PivotFunction[] usual = Ask is { } a && !_panel.HoldsNumbers(a.Column) ? [PivotFunction.Count] : [PivotFunction.Sum, PivotFunction.Count, PivotFunction.Average, PivotFunction.Min, PivotFunction.Max];
            // What a table from Excel works out is offered, too.
            return [.. usual.Concat(Ask is { } ask && !usual.Contains(ask.Function) ? [ask.Function] : []).Select(f => new Option<PivotFunction>(f, Loc.Get("PivotFn_" + f)))];
        }
    }

    public Option<PivotFunction>? Function
    {
        get => Functions.FirstOrDefault(f => f.Value == Ask?.Function);
        set
        {
            if (value is not null && Ask is { } ask && value.Value != ask.Function)
            {
                _panel.PutValue(_index, ask with { Function = value.Value });
            }
        }
    }

    /// <summary>As it is, or beside the other results: as a part of the whole, added up from line to line…</summary>
    public IReadOnlyList<Option<PivotShow>> Shows
    {
        get
        {
            var (plan, now) = (_panel.Plan, Ask?.Show ?? PivotShow.Plain);
            var hasColumns = plan.Columns.Count > 0;
            var hasGroups = plan.Rows.Count > 1 || plan.Rows is [{ Unit: PivotUnit.Months or PivotUnit.Quarters }];
            PivotShow[] usual = [PivotShow.Plain, PivotShow.PercentOfTotal, .. hasColumns ? [PivotShow.PercentOfColumn, PivotShow.PercentOfRow] : (PivotShow[])[], .. hasGroups ? [PivotShow.PercentOfParentRow] : (PivotShow[])[],
                PivotShow.RunningTotal, PivotShow.PercentOfRunningTotal, PivotShow.DifferenceFrom, PivotShow.PercentDifferenceFrom, PivotShow.RankDescending];
            return [.. usual.Concat(usual.Contains(now) ? [] : [now]).Select(s => new Option<PivotShow>(s, Loc.Get("PivotShow_" + s)))];
        }
    }

    public Option<PivotShow>? Show
    {
        get => Shows.FirstOrDefault(s => s.Value == Ask?.Show);
        set
        {
            if (value is not null && Ask is { } ask && value.Value != ask.Show)
            {
                _panel.PutValue(_index, ask with { Show = value.Value });
            }
        }
    }

    internal void Refresh() => RaiseAll();
}

/// <summary>A cell of the small picture of a pivot table.</summary>
public sealed record PivotSketchCell(string Text, bool IsNumber, bool IsStrong);

public sealed record PivotSketchRow(IReadOnlyList<PivotSketchCell> Cells);

/// <summary>
/// Pivot tables: what a list is added up by, and what is worked out. For a list a new one is put together here and seen
/// at once in small; a table that is there already is arranged anew with every choice.
/// </summary>
public sealed class PivotPanel : PanelViewModel
{
    private const int MostRows = 3;
    private const int MostValues = 5;
    private const int SketchRows = 9;
    private const int SketchColumns = 4;

    private PivotTable? _table;
    private PivotSource? _source;
    private ListPlace? _list;
    private string _names = "";
    private PivotBy? _filter;
    private bool _busy;

    /// <summary>The state of the workbook when it was looked at last.</summary>
    private long _seen;

    public PivotPanel(WorkbookViewModel book)
        : base(book, "Pivot_Title")
    {
        MakeCommand = new RelayCommand(Make, () => IsNew && Problem is null);
        RefreshCommand = new RelayCommand(() => Book.RefreshPivots([_table!]), () => IsTable && Reason is null);
        AddRowCommand = new RelayCommand(() => PutBy(false, Plan.Rows.Count, Unused(false)), () => CanAddRow);
        AddValueCommand = new RelayCommand(() => PutValue(Plan.Values.Count, NextValue()), () => CanAddValue);
        AllCommand = new RelayCommand(on => TickAll((bool)on!));
        NoFilterCommand = new RelayCommand(RemoveFilter, () => IsPageFilter);
        SourceCommand = new RelayCommand(() => Book.GoTo(_source!.Sheet, _source.Area), () => IsTable && _source is not null);
        PlainCommand = new RelayCommand(MakePlain, () => IsTable);
        DeleteCommand = new RelayCommand(() => Book.DeletePivot(_table!), () => IsTable);
        Look(true);
    }

    public ICommand MakeCommand { get; }

    public ICommand RefreshCommand { get; }

    public ICommand AddRowCommand { get; }

    public ICommand AddValueCommand { get; }

    public ICommand AllCommand { get; }

    public ICommand NoFilterCommand { get; }

    public ICommand SourceCommand { get; }

    public ICommand PlainCommand { get; }

    public ICommand DeleteCommand { get; }

    public override bool StartsAtTop => true;

    public override bool ShowsTop => true;

    /// <summary>The arrangement: that of the table, or of the one to be made.</summary>
    internal PivotPlan Plan { get; private set; } = new();

    // ---- What the panel is about ----

    public bool IsTable => _table is not null;

    public bool IsNew => _table is null && _source is not null;

    /// <summary>There is nothing here to add up.</summary>
    public bool HasNothing => _table is null && _source is null && Reason is null;

    /// <summary>Why nothing can be made of the list, or why the table cannot be refreshed.</summary>
    public string? Reason { get; private set; }

    public string? TableReason => IsTable ? Reason : null;

    public string? ListReason => IsTable ? null : Reason;

    /// <summary>The list has changed since the table was worked out.</summary>
    public bool IsOld { get; private set; }

    public bool IsFresh => IsTable && Reason is null && !IsOld;

    /// <summary>The table can be refreshed, but is arranged in a way this panel has no words for.</summary>
    public bool IsOnlyFresh => IsTable && Reason is null && !_canArrange;

    private bool _canArrange;

    public bool CanArrange => IsNew || IsTable && Reason is null && _canArrange;

    public bool HasPlace => _source is not null;

    public string AreaText => IsTable
        ? _source is null ? "" : Loc.F("Pivot_From", _source.Table?.Name ?? Printer.SheetPrefix(new SheetSpec(_source.Sheet.Name)) + A1.Range(_source.Area))
        : _list is null ? "" : Loc.F("List_Area", A1.Range(_list.Area));

    /// <summary>The columns of the list, by their names.</summary>
    internal IReadOnlyList<Option<int>> Names => _source is null ? [] : [.. _source.Names.Take(200).Select((n, i) => new Option<int>(i, n.ReplaceLineEndings(" ").Trim()))];

    private ListPlace? DataPlace => _source is { } s ? new ListPlace(s.Sheet, s.Area, true) : null;

    internal bool HoldsDates(int column) => DataPlace is { } p && column < p.Area.Cols && Editor.HoldsDates(p, column);

    internal bool HoldsNumbers(int column) => DataPlace is { } p && column < p.Area.Cols && (Editor.HoldsNumbers(p, column) || Editor.HoldsDates(p, column));

    /// <summary>The table at the active cell; beside it that of the sheet, unless the cell is in a list of its own.</summary>
    private PivotTable? Find(out ListPlace? list)
    {
        list = null;
        if (!Book.IsWorksheet)
        {
            return null;
        }
        var at = Book.Place.Active;
        var pivots = Book.Sheet.Pivots;
        if (pivots.At(at.Row, at.Col) is { } here)
        {
            return here;
        }
        var around = ListPanel.ListHere(Book);
        if (!pivots.All.Any(p => p.Overlaps(around.Area)) && around.Area.Rows > 1 && around.HasRows && Editor.Book.Calculator.ValuesIn(Book.Sheet, around.Data).Any())
        {
            list = around;
            return null;
        }
        return pivots.All.FirstOrDefault(p => p.Part == _table?.Part) ?? pivots.All.FirstOrDefault();
    }

    /// <param name="again">What is in the cells may have changed.</param>
    private void Look(bool again)
    {
        if (_busy)
        {
            return;
        }
        _seen = Book.Book.History.Position;
        _ranges.Clear();
        var (before, was) = (_table, _source);
        if (IsNew && _names.Length > 0)
        {
            // Whoever clicks somewhere else and comes back finds the arrangement as it was.
            _kept[(was!.Sheet, _names)] = Plan;
        }
        var table = Find(out var list);
        if (!again && table == before && (table is not null || list?.Sheet == _list?.Sheet && list?.Area == _list?.Area))
        {
            return;
        }
        (_table, _list, _source, Reason, IsOld, _canArrange) = (table, list, null, null, false, false);
        try
        {
            if (table is not null)
            {
                (_source, IsOld) = Book.FindOut(() => (Editor.PivotProblem(table) is { } e ? throw e : Editor.SourceOf(table), Editor.IsPivotOld(table)));
                if (_source is not null && Editor.PlanOf(table, _source) is { } plan)
                {
                    (Plan, _canArrange) = (plan, true);
                }
            }
            else if (list is not null)
            {
                _source = Book.FindOut(() => Editor.PivotSourceOf(list));
            }
        }
        catch (EditRefusedException e)
        {
            Reason = Loc.F(e.Key, e.Args);
        }
        var names = _source is null ? "" : string.Join('\t', _source.Names);
        if (table?.Part != before?.Part || table is null && (names != _names || was?.Sheet != _source?.Sheet))
        {
            _filter = null;
            if (IsNew && _source is not null)
            {
                Plan = _kept.TryGetValue((_source.Sheet, names), out var kept) ? kept : FirstPlan();
            }
        }
        _names = names;
        Refresh();
    }

    public override void PlaceChanged()
    {
        // Going about in the same list or table changes nothing.
        var (at, a) = (Book.Place.Active, Book.Place.Area);
        if (_table is null && _list is { } list && Book.Sheet == list.Sheet && list.Area.Contains(at.Row, at.Col) && !(a != list.Area && a.Contains(list.Area)))
        {
            return;
        }
        Look(false);
    }

    public override void ContentChanged()
    {
        if (Book.Book.History.Position != _seen)
        {
            Look(true);
        }
    }

    public override void SheetChanged()
    {
        if (Book.IsWorksheet)
        {
            Look(true);
        }
        else
        {
            Book.ClosePanel();
        }
    }

    public override void LanguageChanged() => Look(true);

    /// <summary>What most people want of such a list: its numbers by category, or by month.</summary>
    private readonly Dictionary<(Sheet, string), PivotPlan> _kept = [];

    private PivotPlan FirstPlan()
    {
        var place = DataPlace!;
        var by = Editor.GroupColumnOf(place);
        var value = Editor.NumberColumnsOf(place).Where(c => c != by).Select(c => (int?)c).FirstOrDefault();
        return new PivotPlan { Rows = [By(by)], Values = [value is { } v ? new PivotAsk(v) : new PivotAsk(by, PivotFunction.Count)] };
    }

    // ---- Down and across ----

    /// <summary>Days go by month at once; numbers, when there are many different ones, by ranges.</summary>
    private PivotBy By(int column)
    {
        if (HoldsDates(column))
        {
            return new(column, PivotUnit.Months);
        }
        return StepsOf(column) is { Count: > 0 } steps && _ranges[column] is { Different: > ManyNumbers } range ? new(column, PivotUnit.Ranges, steps.FirstOrDefault(s => (range.Most - range.Least) / s <= 12, steps[^1])) : new(column);
    }

    private const int ManyNumbers = 20;
    private readonly Dictionary<int, (double Least, double Most, int Different)?> _ranges = [];

    /// <summary>Round sizes for the ranges of a column of numbers, from a few dozen ranges to a handful; none for other columns.</summary>
    internal IReadOnlyList<double> StepsOf(int column)
    {
        if (_source is not { } source || column >= source.Names.Count)
        {
            return [];
        }
        if (!_ranges.TryGetValue(column, out var range))
        {
            _ranges[column] = range = Book.FindOut(() => Editor.PivotRange(source, column));
        }
        if (range is not { Different: > 5 } r || !(r.Most - r.Least is > 0 and < 1e12))
        {
            return [];
        }
        var steps = new List<double>();
        for (var e = (int)Math.Floor(Math.Log10(r.Most - r.Least)) - 2; steps.Count < 5; e++)
        {
            foreach (var n in new[] { 1, 2, 5 })
            {
                // As the user would write it: 0.05 and not 0.05000000000000001.
                var step = (double)((decimal)n * (decimal)Math.Pow(10, e));
                if (steps.Count < 5 && (r.Most - r.Least) / step <= 45)
                {
                    steps.Add(step);
                }
            }
        }
        return steps;
    }

    public ObservableCollection<PivotByLine> Rows { get; } = [];

    public ObservableCollection<PivotByLine> Across { get; } = [];

    internal PivotBy? By(bool across, int index) => (across ? Plan.Columns : Plan.Rows).ElementAtOrDefault(index);

    /// <summary>The first column nothing is done with yet; those with few different entries are the better ones.</summary>
    private int? Unused(bool numbers)
    {
        var free = Names.Select(n => n.Value).Where(c => !Plan.Uses(c) && Plan.Values.All(v => v.Column != c)).ToList();
        return free.Where(c => Editor.HoldsNumbers(DataPlace!, c) == numbers).Concat(free).Select(c => (int?)c).FirstOrDefault();
    }

    public bool CanAddRow => CanArrange && Plan.Rows.Count < MostRows && Unused(false) is not null;

    /// <summary>Puts a column into a place. The one that was there goes where the other comes from, so they change places.</summary>
    internal void PutBy(bool across, int index, int? column)
    {
        List<PivotBy> rows = [.. Plan.Rows], columns = [.. Plan.Columns];
        var filters = Plan.Filters.Where(f => f.Column != column).ToList();
        var here = across ? columns : rows;
        var old = here.ElementAtOrDefault(index);
        if (column is not { } c)
        {
            if (index < here.Count)
            {
                here.RemoveAt(index);
            }
        }
        else
        {
            var by = rows.Concat(columns).FirstOrDefault(b => b.Column == c) ?? By(c);
            foreach (var list in new[] { rows, columns })
            {
                if (list.FindIndex(b => b.Column == c) is >= 0 and var at)
                {
                    if (old is not null)
                    {
                        list[at] = old;
                    }
                    else if (list != rows || rows.Count > 1)
                    {
                        list.RemoveAt(at);
                    }
                    else
                    {
                        // The only thing down goes across: something else has to come in its place.
                        if (Unused(false) is not { } other)
                        {
                            Refresh();
                            return;
                        }
                        list[at] = By(other);
                    }
                }
            }
            if (index < here.Count)
            {
                here[index] = by;
            }
            else
            {
                here.Add(by);
            }
        }
        Change(Plan with { Rows = rows, Columns = columns, Filters = filters });
    }

    internal void PutUnit(bool across, int index, PivotWay way)
    {
        List<PivotBy> here = [.. across ? Plan.Columns : Plan.Rows];
        here[index] = here[index] with { Unit = way.Unit, Step = way.Step };
        Change(across ? Plan with { Columns = here } : Plan with { Rows = here });
    }

    // ---- What is worked out ----

    public ObservableCollection<PivotValueLine> Values { get; } = [];

    internal PivotAsk? Ask(int index) => Plan.Values.ElementAtOrDefault(index);

    public bool CanAddValue => CanArrange && Plan.Values.Count < MostValues;

    /// <summary>Another column with numbers; or else the same one in another way.</summary>
    private PivotAsk NextValue()
    {
        if (Unused(true) is { } c && Editor.HoldsNumbers(DataPlace!, c))
        {
            return new PivotAsk(c);
        }
        var last = Plan.Values[^1].Column;
        var ways = HoldsNumbers(last) ? (PivotFunction[])[PivotFunction.Sum, PivotFunction.Count, PivotFunction.Average, PivotFunction.Max, PivotFunction.Min] : [PivotFunction.Count];
        return ways.Select(f => new PivotAsk(last, f)).FirstOrDefault(a => !Plan.Values.Contains(a))
            ?? Names.Select(n => new PivotAsk(n.Value, PivotFunction.Count)).FirstOrDefault(a => !Plan.Values.Contains(a)) ?? new PivotAsk(last, PivotFunction.Count);
    }

    internal void PutValue(int index, PivotAsk? ask)
    {
        List<PivotAsk> values = [.. Plan.Values];
        if (ask is null)
        {
            values.RemoveAt(index);
        }
        else if (values.IndexOf(ask) is >= 0 and var same && same != index)
        {
            // It is there already: the two change places.
            if (index < values.Count)
            {
                (values[same], values[index]) = (values[index], ask);
            }
        }
        else if (index < values.Count)
        {
            values[index] = ask;
        }
        else
        {
            values.Add(ask);
        }
        Change(Plan with { Values = values });
    }

    public bool LargestFirst
    {
        get => Plan.LargestFirst;
        set
        {
            if (value != Plan.LargestFirst)
            {
                Change(Plan with { LargestFirst = value });
            }
        }
    }

    /// <summary>How many of the first groups are shown: all, or only the largest or smallest ones.</summary>
    public IReadOnlyList<Option<PivotTop?>> Tops
    {
        get
        {
            PivotTop?[] usual = [null, new(3), new(5), new(10), new(20), new(3, true), new(5, true), new(10, true)];
            return [.. usual.Concat(usual.Contains(Plan.Top) ? [] : [Plan.Top]).Select(t => new Option<PivotTop?>(t, t is null ? Loc.Get("Pivot_TopAll") : Loc.F(t.Smallest ? "Pivot_TopSmallest" : "Pivot_TopLargest", t.Count)))];
        }
    }

    public Option<PivotTop?>? Top
    {
        get => Tops.FirstOrDefault(t => t.Value == Plan.Top);
        set
        {
            if (value is not null && value.Value != Plan.Top)
            {
                Change(Plan with { Top = value.Value });
            }
        }
    }

    // ---- Where a new one goes ----

    private PivotGoal _goal;

    /// <summary>A new sheet, or free cells: beside the list or on another sheet, to the right of all there is.</summary>
    public IReadOnlyList<Option<PivotGoal>> Goals
    {
        get
        {
            if (!IsNew)
            {
                return [];
            }
            static CellPos Free(Sheet s, int row) => s.UsedArea is { IsSingle: true } a && s.ValueAt(a.Row1, a.Col1).IsEmpty ? default : new CellPos(row, s.UsedArea.Col2 + 2);
            var home = _source!.Sheet;
            var goals = new List<Option<PivotGoal>> { new(default, Loc.Get("Pivot_OnNew")), new(new(home, Free(home, _source.Area.Row1), true), Loc.Get("Pivot_OnThis")) };
            goals.AddRange(Book.Book.Sheets.Where(s => s != home && s is { IsWorksheet: true, State: SheetState.Visible }).Take(30).Select(s => new Option<PivotGoal>(new(s, Free(s, 0)), Loc.F("Pivot_OnSheet", s.Name))));
            return goals;
        }
    }

    public Option<PivotGoal>? Goal
    {
        get => Goals.FirstOrDefault(g => g.Value.Sheet == _goal.Sheet) ?? Goals.FirstOrDefault();
        set
        {
            if (value is not null && value.Value.Sheet != _goal.Sheet)
            {
                _goal = value.Value;
                Raise(nameof(Goal));
                Raise(nameof(MakeText));
            }
        }
    }

    public string MakeText => Loc.Get(_goal.Sheet is null ? "Pivot_Make" : "Pivot_MakeHere");

    // ---- What is left out ----

    /// <summary>What can be chosen from: the columns; those with days by year and by month.</summary>
    public IReadOnlyList<Option<PivotBy?>> FilterColumns
    {
        get
        {
            var all = new List<Option<PivotBy?>> { new(null, Loc.Get("Pivot_NoFilter")) };
            foreach (var n in Names)
            {
                var used = Plan.Rows.Concat(Plan.Columns).FirstOrDefault(b => b.Column == n.Value);
                IEnumerable<PivotBy> ways = used is null ? HoldsDates(n.Value) ? [new(n.Value, PivotUnit.Years), new(n.Value, PivotUnit.Months)] : [new(n.Value)]
                    : used.Unit is PivotUnit.Months or PivotUnit.Quarters ? [used with { Unit = PivotUnit.Years }, used] : [used];
                ways = ways.Concat(Plan.Filters.Where(f => f.Column == n.Value && !ways.Contains(f)));
                all.AddRange(ways.Select(b => new Option<PivotBy?>(b, (b.Unit is { } u ? Loc.F("Pivot_FilterUnit", n.Text, Loc.Get("PivotUnit_" + u)) : n.Text) + (IsFiltered(b) ? " " + Loc.Get("Pivot_Filtered") : ""))));
            }
            return all;
        }
    }

    private bool IsFiltered(PivotBy by) => Plan.Hidden.TryGetValue(by, out var names) && names.Count > 0;

    public Option<PivotBy?>? FilterColumn
    {
        get => FilterColumns.FirstOrDefault(c => c.Value == _filter);
        set
        {
            if (value is not null && value.Value != _filter)
            {
                _filter = value.Value;
                Refresh();
            }
        }
    }

    public bool HasFilter => _filter is not null;

    public IReadOnlyList<ColumnTick> Items { get; private set; } = [];

    /// <summary>The filter stands above the table, with a column nothing else is done with.</summary>
    public bool IsPageFilter => _filter is { } f && Plan.Filters.Any(x => x.Column == f.Column);

    /// <summary>At least one has to stay.</summary>
    public string? ItemsProblem { get; private set; }

    private void ReadItems()
    {
        ItemsProblem = null;
        IReadOnlyList<PivotChoice> choices = [];
        if (_filter is { } f && _source is { } s && FilterColumns.Any(c => c.Value == f))
        {
            try
            {
                var (t, plan) = (IsOld ? null : _table, WithFilter(f));
                choices = Book.FindOut(() => t is not null && Editor.PivotChoices(t, s.Names[f.Column], f.Unit, f.Step) is { Count: > 0 } known ? known : Editor.PivotChoices(s, plan, f)) ?? [];
            }
            catch (EditRefusedException e)
            {
                ItemsProblem = Loc.F(e.Key, e.Args);
            }
        }
        else
        {
            _filter = null;
        }
        // The same boxes stay as long as they stand for the same things, so the keyboard stays where it is.
        if (!Items.Select(i => i.Text).SequenceEqual(choices.Select(c => c.Name)))
        {
            Items = [.. choices.Select((c, i) => new ColumnTick(i, c.Name, !c.Hidden, ItemsChanged))];
        }
        else
        {
            _busy = true;
            foreach (var (item, choice) in Items.Zip(choices))
            {
                item.IsOn = !choice.Hidden;
            }
            _busy = false;
        }
    }

    /// <summary>The plan with a column to choose from; when nothing else is done with the column, it stands above the table.</summary>
    private PivotPlan WithFilter(PivotBy by) => Plan.Uses(by.Column) ? Plan.Filters.Any(f => f.Column == by.Column && !Covers(f, by)) ? Plan with { Filters = [.. Plan.Filters.Select(f => f.Column == by.Column ? by : f)] } : Plan : Plan with { Filters = [.. Plan.Filters, by] };

    /// <summary>Months come with their years.</summary>
    private static bool Covers(PivotBy filter, PivotBy by) => filter == by || filter.Unit is PivotUnit.Months or PivotUnit.Quarters && by.Unit == PivotUnit.Years;

    private void ItemsChanged()
    {
        if (_busy || _filter is not { } f)
        {
            return;
        }
        var hidden = Items.Where(i => !i.IsOn).Select(i => i.Text).ToHashSet();
        if (hidden.Count == Items.Count)
        {
            // Until one is ticked again nothing happens.
            ItemsProblem = Loc.Get("Pivot_TickOne");
            Raise(nameof(ItemsProblem));
            return;
        }
        var all = new Dictionary<PivotBy, IReadOnlySet<string>>(Plan.Hidden) { [f] = hidden };
        if (hidden.Count == 0)
        {
            all.Remove(f);
        }
        Change(WithFilter(f) with { Hidden = all });
    }

    private void TickAll(bool on)
    {
        _busy = true;
        foreach (var i in Items)
        {
            i.IsOn = on;
        }
        _busy = false;
        ItemsChanged();
    }

    private void RemoveFilter()
    {
        var column = _filter!.Column;
        _filter = null;
        Change(Plan with { Filters = [.. Plan.Filters.Where(f => f.Column != column)] });
    }

    // ---- Changing ----

    /// <summary>What was left out only counts as long as the table is arranged by it.</summary>
    private static PivotPlan Tidy(PivotPlan plan)
    {
        var used = plan.Rows.Concat(plan.Columns).Concat(plan.Filters).ToList();
        return plan with { Hidden = plan.Hidden.Where(h => used.Any(b => b.Column == h.Key.Column && Covers(b, h.Key))).ToDictionary(h => h.Key, h => h.Value) };
    }

    private void Change(PivotPlan plan)
    {
        plan = Tidy(plan);
        if (_table is { } t)
        {
            PivotDone? done = null;
            _busy = true;
            if (Book.Do(() => done = Editor.ChangePivot(t, plan)))
            {
                _table = done!.Table;
                Book.WidenFor([_table.Part]);
                if (Book.OfCharts() is { Length: > 0 } charts)
                {
                    Book.Shell.ShowToast(charts.Trim());
                }
            }
            _busy = false;
            Look(true);
            return;
        }
        Plan = plan;
        Refresh();
    }

    // ---- The small picture ----

    public IReadOnlyList<PivotSketchRow> Sketch { get; private set; } = [];

    public string SketchSize { get; private set; } = "";

    /// <summary>Why no table can be made as things are chosen.</summary>
    public string? Problem { get; private set; }

    private void ReadSketch()
    {
        (Sketch, SketchSize, Problem) = ([], "", null);
        if (!IsNew || _source is not { } source)
        {
            return;
        }
        try
        {
            var plan = Plan;
            if (Book.FindOut(() => Editor.PreviewPivot(source, plan, SketchRows, SketchColumns)) is not { } p)
            {
                return;
            }
            Sketch = [.. Enumerable.Range(0, p.Cells.GetLength(0)).Select(r => new PivotSketchRow([.. Enumerable.Range(0, p.Cells.GetLength(1)).Select(c => new PivotSketchCell(p.Cells[r, c] ?? "", p.Numbers[r, c], p.Strong[r]))]))];
            SketchSize = p.Rows > SketchRows || p.Columns > SketchColumns ? Loc.F("Pivot_Size", p.Rows, p.Columns) : "";
        }
        catch (EditRefusedException e)
        {
            Problem = Loc.F(e.Key, e.Args);
        }
    }

    private void Refresh()
    {
        static void Fit<T>(ObservableCollection<T> lines, int count, Func<int, T> make)
        {
            while (lines.Count > count)
            {
                lines.RemoveAt(lines.Count - 1);
            }
            while (lines.Count < count)
            {
                lines.Add(make(lines.Count));
            }
        }
        // First what has to be found out: while that goes on nothing new may be shown that would ask the workbook itself.
        ReadItems();
        ReadSketch();
        var show = CanArrange;
        Fit(Rows, show ? Plan.Rows.Count : 0, i => new PivotByLine(this, false, i));
        Fit(Across, show ? Math.Max(1, Plan.Columns.Count) : 0, i => new PivotByLine(this, true, i));
        Fit(Values, show ? Plan.Values.Count : 0, i => new PivotValueLine(this, i));
        foreach (var line in Rows.Concat(Across))
        {
            line.Refresh();
        }
        foreach (var line in Values)
        {
            line.Refresh();
        }
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
    }

    // ---- The buttons at the bottom ----

    private void Make()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        Look(true);
        PivotDone? done = null;
        var goal = Goal?.Value ?? default;
        if (IsNew && Problem is null && Book.Do(() => done = Editor.AddPivot(_source!, Plan, Loc.Get("Pivot_Sheet"), goal.Sheet is { } to ? (to, goal.Cell) : null)))
        {
            _goal = default;
            var table = done!.Table;
            Book.Show(table.Sheet);
            Book.Place.Go(table.Body.Row1, table.Body.Col1);
            Book.WidenFor([table.Part]);
            Look(true);
            if (IsOverSheet)
            {
                // What has been made is to be seen.
                Book.ClosePanel();
                Book.Shell.ShowToast(goal.Sheet is null ? Loc.Get("Pivot_MadeUnder") : Loc.F("Pivot_MadeOn", table.Sheet.Name));
                return;
            }
            Book.Shell.ShowToast(goal.Sheet is null ? Loc.Get("Pivot_Made") : Loc.F("Pivot_MadeOn", table.Sheet.Name));
        }
    }

    private void MakePlain()
    {
        if (Book.Do(() => Editor.MakePivotPlain(_table!)))
        {
            Book.ClosePanel();
            Book.Shell.ShowToast(Loc.Get("Pivot_PlainDone"));
        }
    }
}
