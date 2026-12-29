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
public readonly record struct PivotWay(PivotUnit? Unit, double Step = 0, bool Alone = false);

/// <summary>Something to arrange by or to work out: a column of the list, or what the user has made of it: groups put together by hand, a calculated field.</summary>
/// <param name="Column">Its number; -1 for nothing, or for a calculated field.</param>
public readonly record struct PivotPick(int Column, string? Own = null);

/// <summary>What stands under the groups: the usual total, none, or totals of other kinds.</summary>
public enum PivotUnder { Usual, None, Own }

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

    public string RemoveLabel => Loc.F("Pivot_Remove", OwnName);

    /// <summary>What the line is called where several are of the same column.</summary>
    private string OwnName => By is { } by && _panel.PartsBeside(_across, _index, by.Column).Count > 0 ? _panel.NameOf(by) : Column?.Text ?? "";

    /// <summary>The first line down must be there; the one across says so itself when there is none.</summary>
    public bool CanRemove => _index > 0;

    private PivotPick Pick => By is { } by ? new(by.Column, by.Hand) : new(-1);

    public IReadOnlyList<Option<PivotPick>> Columns => [.. _across && _index == 0 ? [new Option<PivotPick>(new(-1), Loc.Get("Pivot_NoColumn"))] : (Option<PivotPick>[])[], .. _panel.Names, .. _panel.Hands];

    public Option<PivotPick>? Column
    {
        get => Columns.FirstOrDefault(c => c.Value == Pick);
        set
        {
            if (value is not null && value.Value != Pick)
            {
                _panel.PutBy(_across, _index, value.Value.Column < 0 ? null : value.Value);
            }
        }
    }

    private bool IsOfDays => By is { Hand: null } by && _panel.HoldsDates(by.Column);

    public bool HasUnits => IsOfDays || By is { Hand: null } by && _panel.StepsOf(by.Column).Count > 0;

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
                // The same column may stand in several lines, each with a way of its own: years, and in them quarters, and in them months.
                var others = _panel.PartsBeside(_across, _index, by.Column);
                PivotWay[] ways = [new(PivotUnit.Months), new(PivotUnit.Quarters), new(PivotUnit.Years), new(PivotUnit.Days, 7), new(null)];
                PivotWay[] alone = [new(PivotUnit.Months, 0, true), new(PivotUnit.Quarters, 0, true)];
                return [.. ways.Concat(alone).Append(Way).Distinct().Where(w => w == Way || !new PivotBy(by.Column, w.Unit, w.Step) { Alone = w.Alone }.Parts.Any(p => others.Contains(p with { Alone = false }))).Select(w => new Option<PivotWay>(w, Say(w)))];
            }
            // The ranges a table from Excel has are offered, too.
            var steps = _panel.StepsOf(by.Column);
            return [new(new(null), Loc.Get("Pivot_EachNumber")), .. steps.Concat(by.Unit == PivotUnit.Ranges ? [by.Step] : []).Distinct().Order().Select(s => new Option<PivotWay>(new(PivotUnit.Ranges, s), Loc.F("Pivot_ByRange", s)))];
        }
    }

    private PivotWay Way => By is { } by ? new(by.Unit, by.Step, by.Alone) : default;

    private static string Say(PivotWay w) => w switch
    {
        { Unit: PivotUnit.Months, Alone: true } => Loc.Get("Pivot_ByMonthAlone"),
        { Unit: PivotUnit.Quarters, Alone: true } => Loc.Get("Pivot_ByQuarterAlone"),
        { Unit: PivotUnit.Months } => Loc.Get("List_ByMonth"),
        { Unit: PivotUnit.Quarters } => Loc.Get("Pivot_ByQuarter"),
        { Unit: PivotUnit.Years } => Loc.Get("List_ByYear"),
        { Unit: PivotUnit.Days, Step: 7 } => Loc.Get("Pivot_ByWeek"),
        { Unit: PivotUnit.Days, Step: > 1 } => Loc.F("Pivot_ByDays", w.Step),
        { Unit: PivotUnit.Days } => Loc.Get("Pivot_ByDayOfYear"),
        { Unit: PivotUnit.Hours } => Loc.Get("Pivot_ByHour"),
        { Unit: PivotUnit.Minutes } => Loc.Get("Pivot_ByMinute"),
        { Unit: PivotUnit.Seconds } => Loc.Get("Pivot_BySecond"),
        _ => Loc.Get("List_ByDay"),
    };

    public string UnitLabel => Loc.Get(IsOfDays ? "List_Unit" : "Pivot_RangeLabel");

    public Option<PivotWay>? Unit
    {
        get => HasUnits ? Units.FirstOrDefault(u => u.Value == Way) : null;
        set
        {
            if (value is not null && By is not null && value.Value != Way)
            {
                _panel.PutUnit(_across, _index, value.Value);
            }
        }
    }

    // ---- What stands under its groups ----

    /// <summary>The parts with something below them: those have groups with totals.</summary>
    private IReadOnlyList<PivotBy> Groups => _panel.GroupsOf(_across, _index);

    private IReadOnlyList<PivotFunction>? Kinds => Groups.Select(g => _panel.Plan.Totals?.GetValueOrDefault(g)).FirstOrDefault(k => k is not null);

    public bool HasTotals => Groups.Count > 0;

    public string TotalsLabel => Loc.F("Pivot_Totals", OwnName);

    public IReadOnlyList<Option<PivotUnder>> Unders => [new(PivotUnder.Usual, Loc.Get("PivotUnder_Usual")), new(PivotUnder.None, Loc.Get("PivotUnder_None")), new(PivotUnder.Own, Loc.Get("PivotUnder_Own"))];

    public Option<PivotUnder>? Under
    {
        get => Unders.First(u => u.Value == (Kinds is not { } k ? PivotUnder.Usual : k.Count == 0 ? PivotUnder.None : PivotUnder.Own));
        set
        {
            if (value is not null && value.Value != Under!.Value)
            {
                _panel.PutTotals(Groups, value.Value switch { PivotUnder.Usual => null, PivotUnder.None => [], _ => _panel.AddsUp ? [PivotFunction.Sum, PivotFunction.Average] : [PivotFunction.Count] });
            }
        }
    }

    public bool HasOwnTotals => HasTotals && Kinds is { Count: > 0 };

    private static readonly PivotFunction[] UsualKinds = [PivotFunction.Sum, PivotFunction.Count, PivotFunction.Average, PivotFunction.Max, PivotFunction.Min];

    /// <summary>A box for each kind of total. The last one that is ticked cannot be taken away: for that there is "none".</summary>
    public IReadOnlyList<ColumnTick> Ticks
    {
        get
        {
            var now = Kinds ?? [];
            var all = UsualKinds.Concat(now.Where(k => !UsualKinds.Contains(k))).ToList();
            if (_ticks.Count != all.Count || !_ticks.Select(t => t.Text).SequenceEqual(all.Select(k => Loc.Get("PivotFn_" + k))))
            {
                _ticks = [.. all.Select(k => new ColumnTick((int)k, Loc.Get("PivotFn_" + k), now.Contains(k), TicksChanged))];
            }
            _busy = true;
            foreach (var t in _ticks)
            {
                t.IsOn = now.Contains((PivotFunction)t.Column);
            }
            _busy = false;
            return _ticks;
        }
    }

    private List<ColumnTick> _ticks = [];
    private bool _busy;

    private void TicksChanged()
    {
        if (!_busy)
        {
            var kinds = _ticks.Where(t => t.IsOn).Select(t => (PivotFunction)t.Column).ToList();
            if (kinds.Count > 0)
            {
                _panel.PutTotals(Groups, kinds);
            }
            else
            {
                Raise(nameof(Ticks));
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

    public string RemoveLabel => Loc.F("Pivot_Remove", ((HasFunctions ? Function?.Text : null) + " – " + Column?.Text).Trim(' ', '–'));

    public bool CanRemove => _panel.Plan.Values.Count > 1;

    private PivotPick Pick => Ask is { } ask ? new(ask.Column, ask.Own) : new(-1);

    public IReadOnlyList<Option<PivotPick>> Columns => [.. _panel.Names, .. _panel.OwnFields];

    public Option<PivotPick>? Column
    {
        get => Columns.FirstOrDefault(c => c.Value == Pick);
        set
        {
            if (value is not null && Ask is { } ask && value.Value != Pick)
            {
                if (value.Value.Own is { } own)
                {
                    // It is always worked out from sums.
                    _panel.PutValue(_index, new PivotAsk(-1, PivotFunction.Sum, ask.Show) { Own = own, Base = ask.Base });
                    return;
                }
                // Texts can only be counted; whoever goes from texts to numbers wants their sum.
                bool now = _panel.HoldsNumbers(value.Value.Column), before = ask.Own is not null || _panel.HoldsNumbers(ask.Column);
                _panel.PutValue(_index, new PivotAsk(value.Value.Column, !now ? PivotFunction.Count : !before && ask.Function == PivotFunction.Count ? PivotFunction.Sum : ask.Function, ask.Show) { Base = ask.Base });
            }
        }
    }

    /// <summary>A calculated field is worked out in its own way.</summary>
    public bool HasFunctions => Ask is { Own: null };

    /// <summary>What it is held against, where that is not the usual.</summary>
    public string? AgainstText => Ask is { Base: { } b, Show: not PivotShow.Plain } ? b.Item is null && !b.Next ? Loc.F("Pivot_Along", _panel.NameOf(b.Along)) : Loc.F("Pivot_Against", _panel.NameOf(b.Along), b.Item ?? Loc.Get("Pivot_NextItem")) : null;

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
                _panel.PutValue(_index, ask with { Show = value.Value, Base = null });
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
        AddRowCommand = new RelayCommand(() => PutBy(false, Plan.Rows.Count, Unused(false) is { } free ? new PivotPick(free) : null), () => CanAddRow);
        AddValueCommand = new RelayCommand(() => PutValue(Plan.Values.Count, NextValue()), () => CanAddValue);
        AllCommand = new RelayCommand(on => TickAll((bool)on!));
        NoFilterCommand = new RelayCommand(RemoveFilter, () => IsPageFilter);
        SourceCommand = new RelayCommand(() => Book.GoTo(_source!.Sheet, _source.Area), () => IsTable && _source is not null);
        PlainCommand = new RelayCommand(MakePlain, () => IsTable);
        DeleteCommand = new RelayCommand(() => Book.DeletePivot(_table!), () => IsTable);
        GroupsCommand = new RelayCommand(() => Book.Open(new PivotGroupsPanel(Book, _table!)), () => IsTable && CanArrange);
        FieldsCommand = new RelayCommand(() => Book.Open(new PivotFieldPanel(Book, _table!)), () => IsTable && CanArrange);
        ChartCommand = new RelayCommand(() =>
        {
            if (!_table!.Has(Book.Place.Active.Row, Book.Place.Active.Col))
            {
                Book.Place.Go(_table.Body.Row1, _table.Body.Col1);
            }
            Book.Open(new NewChartPanel(Book));
        }, () => _table is { IsUnderstood: true });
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

    /// <summary>Putting entries together by hand.</summary>
    public ICommand GroupsCommand { get; }

    /// <summary>Calculated fields.</summary>
    public ICommand FieldsCommand { get; }

    /// <summary>A chart that shows the table.</summary>
    public ICommand ChartCommand { get; }

    /// <summary>A chart is made together with a new table.</summary>
    public bool WithChart { get; set => Set(ref field, value); }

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

    /// <summary>Why it cannot be arranged anew.</summary>
    public string? ArrangeReason { get; private set; }

    /// <summary>It can be arranged, and groups and calculated fields can be added.</summary>
    public bool CanAdd => IsTable && CanArrange;

    public bool CanArrange => IsNew || IsTable && Reason is null && _canArrange;

    public bool HasPlace => _source is not null;

    public string AreaText => IsTable
        ? _source is null ? "" : Loc.F("Pivot_From", _source.Table?.Name ?? Printer.SheetPrefix(new SheetSpec(_source.Sheet.Name)) + A1.Range(_source.Area))
        : _list is null ? "" : Loc.F("List_Area", A1.Range(_list.Area));

    /// <summary>The columns of the list, by their names.</summary>
    internal IReadOnlyList<Option<PivotPick>> Names => _source is null ? [] : [.. _source.Names.Take(200).Select((n, i) => new Option<PivotPick>(new(i), n.ReplaceLineEndings(" ").Trim()))];

    /// <summary>The fields with groups the table has.</summary>
    internal IReadOnlyList<Option<PivotPick>> Hands { get; private set; } = [];

    /// <summary>The calculated fields the table has.</summary>
    internal IReadOnlyList<Option<PivotPick>> OwnFields { get; private set; } = [];

    /// <summary>What a column, its groups or its months are called.</summary>
    internal string NameOf(PivotBy by)
    {
        var name = by.Hand ?? _source?.Names.ElementAtOrDefault(by.Column) ?? "";
        return by.Unit is null ? name : Loc.F("Pivot_FilterUnit", name, UnitWord(by));
    }

    private static string UnitWord(PivotBy by) => Loc.Get(by is { Unit: PivotUnit.Days, Step: not 7 } ? "PivotUnit_Day" : "PivotUnit_" + by.Unit);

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
        (_table, _list, _source, Reason, IsOld, _canArrange, ArrangeReason, Hands, OwnFields) = (table, list, null, null, false, false, null, [], []);
        try
        {
            if (table is not null)
            {
                (_source, IsOld) = Book.FindOut(() => (Editor.PivotProblem(table) is { } e ? throw e : Editor.SourceOf(table), Editor.IsPivotOld(table)));
                if (_source is { } from)
                {
                    if (Editor.PlanOf(table, from, out var why) is { } plan)
                    {
                        (Plan, _canArrange) = (plan, true);
                        Hands = [.. Editor.PivotHandNames(table).Select(h => (h.Name, At: from.Names.ToList().FindIndex(n => string.Equals(n, h.Column, StringComparison.OrdinalIgnoreCase)))).Where(h => h.At >= 0).Select(h => new Option<PivotPick>(new(h.At, h.Name), h.Name))];
                        OwnFields = [.. Editor.PivotOwnFields(table).Select(f => new Option<PivotPick>(new(-1, f.Name), Loc.F("Pivot_OwnField", f.Name)))];
                    }
                    else
                    {
                        ArrangeReason = Loc.F(why!.Key, why.Args);
                    }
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
        if (HasHands(column))
        {
            // What is in groups made by hand cannot be put together by month as well.
            return new(column);
        }
        if (HoldsDates(column))
        {
            return new(column, PivotUnit.Months);
        }
        return StepsOf(column) is { Count: > 0 } steps && _ranges[column] is { Different: > ManyNumbers } range ? new(column, PivotUnit.Ranges, steps.FirstOrDefault(s => (range.Most - range.Least) / s <= 12, steps[^1])) : new(column);
    }

    private bool HasHands(int column) => Hands.Any(h => h.Value.Column == column);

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

    /// <summary>What other lines take of the same column, months and quarters whether they stand alone or not.</summary>
    internal HashSet<PivotBy> PartsBeside(bool across, int index, int column) => [.. Plan.Rows.Where((_, i) => across || i != index).Concat(Plan.Columns.Where((_, i) => !across || i != index)).Concat(Plan.Filters).Where(b => b.Column == column && b.Hand is null).SelectMany(b => b.Parts).Select(b => b with { Alone = false })];

    /// <summary>The parts of a line with something below them; and those with totals of their own, wherever they stand.</summary>
    internal IReadOnlyList<PivotBy> GroupsOf(bool across, int index)
    {
        var here = across ? Plan.Columns : Plan.Rows;
        if (here.ElementAtOrDefault(index) is not { } by)
        {
            return [];
        }
        var parts = by.Parts.ToList();
        return [.. parts.Where((p, i) => index < here.Count - 1 || i < parts.Count - 1 || Plan.Totals?.GetValueOrDefault(p) is { Count: > 0 })];
    }

    /// <summary>There are numbers to add up, not only entries to count.</summary>
    internal bool AddsUp => Plan.Values.Any(v => v.Own is not null || DataPlace is { } p && v.Column < p.Area.Cols && Editor.HoldsNumbers(p, v.Column));

    internal void PutTotals(IReadOnlyList<PivotBy> groups, IReadOnlyList<PivotFunction>? kinds)
    {
        if (_isTelling)
        {
            return;
        }
        var all = new Dictionary<PivotBy, IReadOnlyList<PivotFunction>>(Plan.Totals ?? new Dictionary<PivotBy, IReadOnlyList<PivotFunction>>());
        foreach (var g in groups)
        {
            all.Remove(g);
            if (kinds is not null)
            {
                all[g] = kinds;
            }
        }
        Change(Plan with { Totals = all });
    }

    /// <summary>The first column nothing is done with yet; those with few different entries are the better ones.</summary>
    private int? Unused(bool numbers)
    {
        var free = Names.Select(n => n.Value.Column).Where(c => !Plan.Uses(c) && Plan.Values.All(v => v.Column != c)).ToList();
        return free.Where(c => Editor.HoldsNumbers(DataPlace!, c) == numbers).Concat(free).Select(c => (int?)c).FirstOrDefault();
    }

    public bool CanAddRow => CanArrange && Plan.Rows.Count < MostRows && Unused(false) is not null;

    /// <summary>Puts a column into a place. The one that was there goes where the other comes from, so they change places.</summary>
    internal void PutBy(bool across, int index, PivotPick? pick)
    {
        if (_isTelling)
        {
            return;
        }
        bool Is(PivotBy b) => new PivotPick(b.Column, b.Hand) == pick;
        List<PivotBy> rows = [.. Plan.Rows], columns = [.. Plan.Columns];
        var filters = Plan.Filters.Where(f => !Is(f)).ToList();
        var here = across ? columns : rows;
        var old = here.ElementAtOrDefault(index);
        if (pick is not { } c)
        {
            if (index < here.Count)
            {
                here.RemoveAt(index);
            }
        }
        else
        {
            var by = rows.Concat(columns).FirstOrDefault(Is) ?? (c.Own is { } hand ? new PivotBy(c.Column) { Hand = hand } : By(c.Column));
            // The first line that has it: a column of days may have several, and only one of them comes here.
            foreach (var list in new[] { rows, columns }.Where(l => l.Exists(Is)).Take(1))
            {
                if (list.FindIndex(Is) is >= 0 and var at)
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
        if (_isTelling)
        {
            return;
        }
        List<PivotBy> here = [.. across ? Plan.Columns : Plan.Rows];
        here[index] = here[index] with { Unit = way.Unit, Step = way.Step, Alone = way.Alone };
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
        var last = Plan.Values.LastOrDefault(v => v.Own is null)?.Column ?? Names[0].Value.Column;
        var ways = HoldsNumbers(last) ? (PivotFunction[])[PivotFunction.Sum, PivotFunction.Count, PivotFunction.Average, PivotFunction.Max, PivotFunction.Min] : [PivotFunction.Count];
        return ways.Select(f => new PivotAsk(last, f)).FirstOrDefault(a => !Plan.Values.Contains(a))
            ?? Names.Select(n => new PivotAsk(n.Value.Column, PivotFunction.Count)).FirstOrDefault(a => !Plan.Values.Contains(a)) ?? new PivotAsk(last, PivotFunction.Count);
    }

    internal void PutValue(int index, PivotAsk? ask)
    {
        if (_isTelling)
        {
            return;
        }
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
                Change(Plan with { LargestFirst = value, KeepsOrder = false });
            }
        }
    }

    /// <summary>The table has an order this panel has no words for.</summary>
    public bool KeepsOrder => Plan.KeepsOrder;

    public bool HasSeveral => Plan.Values.Count > 1;

    /// <summary>The names of the results stand before some of the groups: this panel has no choice for that.</summary>
    public bool KeepsNames => Plan.ValuesAt is not null;

    /// <summary>The results stand one below the other.</summary>
    public bool ValuesDown
    {
        get => Plan.ValuesDown;
        set
        {
            if (value != Plan.ValuesDown)
            {
                Change(Plan with { ValuesDown = value, ValuesAt = null });
            }
        }
    }

    /// <summary>Stands for conditions this panel has no words for.</summary>
    private static readonly PivotTop KeptTop = new(0);

    /// <summary>How many of the first groups are shown: all, or only the largest or smallest ones.</summary>
    public IReadOnlyList<Option<PivotTop?>> Tops
    {
        get
        {
            PivotTop?[] usual = [null, new(3), new(5), new(10), new(20), new(3, true), new(5, true), new(10, true)];
            return [.. Plan.KeepsFilters ? [new Option<PivotTop?>(KeptTop, Loc.Get("Pivot_TopKept"))] : (Option<PivotTop?>[])[], .. usual.Concat(usual.Contains(Plan.Top) ? [] : [Plan.Top]).Select(t => new Option<PivotTop?>(t, t is null ? Loc.Get("Pivot_TopAll") : Loc.F(t.Smallest ? "Pivot_TopSmallest" : "Pivot_TopLargest", t.Count)))];
        }
    }

    public Option<PivotTop?>? Top
    {
        get => Tops.FirstOrDefault(t => t.Value == (Plan.KeepsFilters ? KeptTop : Plan.Top));
        set
        {
            if (value is not null && value.Value != KeptTop && (Plan.KeepsFilters || value.Value != Plan.Top))
            {
                Change(Plan with { Top = value.Value, KeepsFilters = false });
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
            foreach (var n in Names.Concat(Hands))
            {
                var c = n.Value.Column;
                bool IsHere(PivotBy b) => new PivotPick(b.Column, b.Hand) == n.Value;
                List<PivotBy> ways = [.. Plan.Rows.Concat(Plan.Columns).Where(IsHere).SelectMany(b => b.Parts)];
                if (ways.Count == 0)
                {
                    ways = n.Value.Own is { } hand ? [new(c) { Hand = hand }] : HoldsDates(c) && !HasHands(c) ? [new(c, PivotUnit.Years), new(c, PivotUnit.Months)] : [new(c)];
                }
                ways.AddRange(Plan.Filters.Where(f => IsHere(f) && !ways.Contains(f)));
                all.AddRange(ways.Select(b => new Option<PivotBy?>(b, (b.Unit is null ? n.Text : Loc.F("Pivot_FilterUnit", n.Text, UnitWord(b))) + (IsFiltered(b) ? " " + Loc.Get("Pivot_Filtered") : ""))));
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
    public bool IsPageFilter => _filter is { } f && Plan.Filters.Any(x => Covers(x, f));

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
                var table = _table;
                choices = Book.FindOut(() => t is not null && Editor.ChoicesOf(t, s.Names[f.Column], f) is { Count: > 0 } known ? known : table is not null ? Editor.ChoicesAfter(table, plan, f) : Editor.PivotChoices(s, plan, f)) ?? [];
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
    private PivotPlan WithFilter(PivotBy by)
    {
        if (Plan.Rows.Concat(Plan.Columns).Concat(Plan.Filters).Any(b => Covers(b, by)))
        {
            return Plan;
        }
        // One filter for a column: another way to take it comes in its place.
        var same = Plan.Filters.FirstOrDefault(f => f.Column == by.Column && f.Hand == by.Hand);
        return Plan with { Filters = same is null ? [.. Plan.Filters, by] : [.. Plan.Filters.Select(f => f == same ? by : f)] };
    }

    /// <summary>Months come with their years.</summary>
    private static bool Covers(PivotBy filter, PivotBy by) => filter.Parts.Contains(by);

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
        var by = _filter!;
        _filter = null;
        Change(Plan with { Filters = [.. Plan.Filters.Where(f => !Covers(f, by))] });
    }

    // ---- Changing ----

    /// <summary>What was left out only counts as long as the table is arranged by it.</summary>
    private static PivotPlan Tidy(PivotPlan plan)
    {
        var used = plan.Rows.Concat(plan.Columns).Concat(plan.Filters).ToList();
        return plan with { Hidden = plan.Hidden.Where(h => used.Any(b => Covers(b, h.Key))).ToDictionary(h => h.Key, h => h.Value), Totals = plan.Totals?.Where(t => used.Any(b => Covers(b, t.Key))).ToDictionary(t => t.Key, t => t.Value) };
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
                Book.TellOfPivot(done, null);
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
        _isTelling = true;
        try
        {
            foreach (var line in Rows.Concat(Across))
            {
                line.Refresh();
            }
            foreach (var line in Values)
            {
                line.Refresh();
            }
            RaiseAll();
        }
        finally
        {
            _isTelling = false;
        }
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// The lists are being filled anew. What stays chosen in one of them is told as if the user had chosen it once more: after a choice that was refused that would try it again, and again, without an end.
    /// </summary>
    private bool _isTelling;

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
            if (WithChart)
            {
                Book.AddChartWith(table);
            }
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
        var hasCharts = Editor.ChartsOf(_table!).Count > 0;
        if (Book.Do(() => Editor.MakePivotPlain(_table!)))
        {
            Book.ClosePanel();
            Book.Shell.ShowToast(Loc.Get("Pivot_PlainDone") + (hasCharts ? " " + Loc.Get("Pivot_PlainChart") : ""));
        }
    }
}
