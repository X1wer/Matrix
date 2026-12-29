// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A result that is to be seen in a table.</summary>
public sealed record ResultChoice(Sheet Sheet, CellPos At, string Text, bool CanRemove)
{
    public string RemoveText => Loc.F("Cases_Forget", Text);
}

/// <summary>One of the numbers that change in a table: which one, and from where to where.</summary>
public sealed class ChangingNumber(WorkbookViewModel book, int most, Action changed) : ObservableObject
{
    private (Sheet Sheet, CellPos At)? _cell;
    private string _from = "", _to = "", _step = "";

    public IReadOnlyList<InputChoice> Choices { get; private set; } = [];

    public bool HasChoices => Choices.Count > 0;

    public bool IsSet => _cell is not null;

    /// <summary>What the list below it does not say already.</summary>
    public string? CellText => _cell is var (sheet, at) ? HasChoices ? null : CellWords.Choice(book.Sheet, sheet, at) : Loc.Get("WhatIf_NoNumber");

    internal (Sheet Sheet, CellPos At)? Cell => _cell;

    public InputChoice? Chosen
    {
        get => _cell is var (sheet, at) ? Choices.FirstOrDefault(i => i.Sheet == sheet && i.At == at) : null;
        set
        {
            if (value is not null && _cell != (value.Sheet, value.At))
            {
                Set(value.Sheet, value.At);
                changed();
            }
        }
    }

    public string From { get => _from; set => Typed(ref _from, value); }

    public string To { get => _to; set => Typed(ref _to, value); }

    public string Step { get => _step; set => Typed(ref _step, value); }

    private void Typed(ref string field, string value)
    {
        if (Set(ref field, value))
        {
            Work();
            changed();
        }
    }

    /// <summary>The numbers one after the other; null when what was typed gives none.</summary>
    internal IReadOnlyList<double>? Values { get; private set; }

    /// <summary>"11 numbers: 2%, 2.5%, 3% … 7%", or what is wrong.</summary>
    public string ValuesText { get; private set; } = "";

    internal void Set(Sheet sheet, CellPos at)
    {
        _cell = (sheet, at);
        // Around the number of now, in steps somebody would think of: five below and five above.
        var v = sheet.ValueAt(at.Row, at.Col) is { IsNumber: true } n ? n.Number : 0;
        var isDate = NumberFormat.For(sheet.Book.Styles[sheet.StyleAt(at.Row, at.Col)].Format).IsDate;
        var step = isDate || v == 0 ? 1 : Nice(Math.Abs(v) / 10);
        if (v == Math.Floor(v) && step < 1)
        {
            step = 1;
        }
        double from = v == 0 ? 0 : Tidy(v - (5 * step)), to = v == 0 ? 10 : Tidy(v + (5 * step));
        // What is above nothing is hardly ever meant to be nothing, or less.
        while (v > 0 && from <= 0)
        {
            from = Tidy(from + step);
        }
        while (v < 0 && to >= 0)
        {
            to = Tidy(to - step);
        }
        _from = book.Editor.TypedText(sheet, at, from);
        _to = book.Editor.TypedText(sheet, at, to);
        _step = isDate ? NumberFormat.General(step, sheet.Book.Culture) : book.Editor.TypedText(sheet, at, step);
        Work();
        RaiseAll();
    }

    internal void Clear()
    {
        (_cell, Values, ValuesText) = (null, null, "");
        RaiseAll();
    }

    internal void Offer(IReadOnlyList<InputChoice> choices)
    {
        Choices = _cell is var (sheet, at) && !choices.Any(c => c.Sheet == sheet && c.At == at) ? [new InputChoice(sheet, at, CellWords.Choice(book.Sheet, sheet, at)), .. choices] : choices;
        RaiseAll();
    }

    private static double Tidy(double v) => Math.Round(v * 1e12, 0) is var r && Math.Abs(r) < 1e27 ? (double)((decimal)r / 1_000_000_000_000m) : v;

    /// <summary>1, 2 or 5 and noughts, whichever is nearest.</summary>
    private static double Nice(double v)
    {
        var tens = Math.Pow(10, Math.Floor(Math.Log10(v)));
        var part = v / tens;
        return Tidy((part < 1.5 ? 1 : part < 3.5 ? 2 : part < 7.5 ? 5 : 10) * tens) is var nice && nice > 0 ? nice : v;
    }

    private void Work()
    {
        Values = null;
        ValuesText = "";
        if (_cell is not var (sheet, at))
        {
            return;
        }
        double? Number(string text) => book.Editor.ReadTyped(sheet, at, text.Trim()) is { IsNumber: true } v ? v.Number : null;
        // A step of days is a number, also where the cell shows a day.
        var isDate = NumberFormat.For(sheet.Book.Styles[sheet.StyleAt(at.Row, at.Col)].Format).IsDate;
        double? step = isDate ? InputParser.TryNumber(_step.Trim(), sheet.Book.Culture, sheet.Book.Date1904, out var days) ? days : null : Number(_step);
        if (Number(_from) is not { } from || Number(_to) is not { } to || step is not { } by)
        {
            ValuesText = Loc.F("WhatIf_NotNumbers", CellWords.Short((Number(_from) is null ? _from : Number(_to) is null ? _to : _step).Trim(), 40));
        }
        else if (Math.Abs(by) == 0)
        {
            ValuesText = Loc.Get("WhatIf_NoStep");
        }
        else if (Editor.Series(from, to, by, most) is not { } all)
        {
            ValuesText = Loc.F("WhatIf_TooMany", most);
        }
        else
        {
            Values = all;
            string Say(double v) => book.Editor.TypedText(sheet, at, v);
            ValuesText = Loc.F("WhatIf_Values", all.Count, all.Count <= 4 ? string.Join("; ", all.Select(Say)) : string.Join("; ", all.Take(3).Select(Say)) + " … " + Say(all[^1]));
        }
        Raise(nameof(ValuesText));
    }

    internal void Said() => RaiseAll();
}

/// <summary>
/// A "what if" table: how a result changes with one number, or with two. On a table that is there already the panel says what it shows, and can take it out again.
/// </summary>
public sealed class WhatIfTablePanel : TakesCellsPanel
{
    private const string Result = "result";
    private const string One = "first";
    private const string Two = "second";
    private const int MostInputs = 40;

    private readonly List<(Sheet Sheet, CellPos At)> _results = [];
    private bool _hasSecond;
    private bool _isHere;
    private bool _isNew;
    private string? _problem;
    private long _known = -1;

    public WhatIfTablePanel(WorkbookViewModel book)
        : base(book, "WhatIf_Title")
    {
        First = new ChangingNumber(book, WhatIfTable.MostRows, Changed);
        Second = new ChangingNumber(book, WhatIfTable.MostColumns, Changed);
        MakeCommand = new RelayCommand(() => ShellHost.Watch(MakeAsync()), () => !HasTable);
        RemoveCommand = new RelayCommand(r => RemoveResult((ResultChoice)r!));
        DeleteCommand = new RelayCommand(Delete, () => HasTable);
        CatchUpCommand = new RelayCommand(CatchUp, () => IsBehind);
        NewCommand = new RelayCommand(() =>
        {
            _isNew = true;
            Begin();
        });
        Begin();
    }

    public override bool StartsAtTop => true;

    public ICommand MakeCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand CatchUpCommand { get; }

    public ICommand NewCommand { get; }

    public override ICommand? DefaultCommand => HasTable ? null : MakeCommand;

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    private CellPos Active => Editor.Owner(Book.Sheet, Book.Place.Active);

    private void Begin()
    {
        _results.Clear();
        First.Clear();
        Second.Clear();
        (_hasSecond, _isHere, Problem) = (false, false, null);
        if (Book.IsWorksheet)
        {
            if (Editor.FormulaOf(Book.Sheet, Active) is not null && Table is null)
            {
                _results.Add((Book.Sheet, Active));
            }
            else if (Book.Sheet.ValueAt(Active.Row, Active.Col).IsNumber && Table is null)
            {
                First.Set(Book.Sheet, Active);
            }
        }
        ReadInputs(true);
        Read();
    }

    // ---- One that is there ----

    private Formula? Table => Book.IsWorksheet ? Editor.WhatIfTableAt(Book.Sheet, Active) : null;

    public bool HasTable => !_isNew && Table is not null;

    public bool HasNoTable => !HasTable;

    public string TableText { get; private set; } = "";

    /// <summary>Its numbers are from before the last change.</summary>
    public bool IsBehind => HasTable && Table is { } t && Editor.IsTableBehind(t);

    private void Read()
    {
        _known = Editor.Book.History.Position;
        if (HasTable && Table is { ArrayArea: { } results } t)
        {
            var (row, col) = DataTables.InputsOf(t);
            string Say(CellPos? at) => at is { } p ? CellWords.Label(Book.Sheet, p) is { Length: > 0 } label ? $"{label} ({p})" : p.ToString() : Loc.Get("WhatIf_Gone");
            TableText = Loc.F("WhatIf_There", A1.Range(DataTables.Whole(results))) + " " + (DataTables.IsBroken(t) ? Loc.Get("WhatIf_Broken")
                : row is not null && col is not null ? Loc.F("WhatIf_ShowsTwo", Say(col), Say(row)) : Loc.F(row is null ? "WhatIf_ShowsLeft" : "WhatIf_ShowsAbove", Say(row ?? col)));
        }
        RaiseAll();
        First.Said();
        Second.Said();
    }

    private void Delete()
    {
        if (Table is { } t && Book.Sheet is var sheet && Book.Do(() => Editor.DeleteWhatIfTable(sheet, t)))
        {
            Read();
            Book.Shell.ShowToast(Loc.Get("WhatIf_Deleted"));
        }
    }

    private void CatchUp()
    {
        Book.CatchUpTables();
        Read();
    }

    // ---- 1. Which result ----

    public IReadOnlyList<ResultChoice> Results => [.. _results.Select(r => new ResultChoice(r.Sheet, r.At, CellWords.Choice(Book.Sheet, r.Sheet, r.At), _results.Count > 1))];

    public bool HasNoResult => _results.Count == 0;

    public bool OffersResult => IsOverSheet || Book.IsWorksheet && Editor.FormulaOf(Book.Sheet, Active) is not null && !_results.Contains((Book.Sheet, Active)) && (_hasSecond || _results.Count < WhatIfTable.MostResults);

    public string TakeResult => IsOverSheet ? Loc.Get("Cases_PickResult") : Loc.F(_results.Count == 0 || _hasSecond ? "Goal_Take" : "WhatIf_TakeMore", Active);

    private void RemoveResult(ResultChoice r)
    {
        _results.Remove((r.Sheet, r.At));
        ReadInputs(false);
        Changed();
    }

    // ---- 2. and 3. Which numbers ----

    public ChangingNumber First { get; }

    public ChangingNumber Second { get; }

    public bool HasSecond
    {
        get => _hasSecond;
        set
        {
            if (Set(ref _hasSecond, value))
            {
                if (value && _results.Count > 1)
                {
                    _results.RemoveRange(1, _results.Count - 1);
                }
                Changed();
            }
        }
    }

    public string TakeNumber => IsOverSheet ? Loc.Get("Check_Pick") : Loc.F("Goal_Take", Active);

    private bool OffersNumber(ChangingNumber n) => IsOverSheet || Book.IsWorksheet && Editor.FormulaOf(Book.Sheet, Active) is null && Book.Sheet.ValueAt(Active.Row, Active.Col).IsNumber && n.Cell != (Book.Sheet, Active) && Table is null;

    public bool OffersFirst => OffersNumber(First);

    public bool OffersSecond => OffersNumber(Second);

    private void ReadInputs(bool choose)
    {
        List<InputChoice> all = [];
        foreach (var (sheet, at) in _results)
        {
            foreach (var i in Editor.InputsOf(sheet, at.Row, at.Col, MostInputs))
            {
                var place = new CellPos(i.Row, i.Col);
                if (all.Count < MostInputs && !all.Exists(c => c.Sheet == i.Sheet && c.At == place))
                {
                    all.Add(new InputChoice(i.Sheet, place, CellWords.Choice(Book.Sheet, i.Sheet, place)));
                }
            }
        }
        if (choose && all.Count == 1 && !First.IsSet)
        {
            First.Set(all[0].Sheet, all[0].At);
        }
        First.Offer(all);
        // Both stand on the sheet of the table.
        Second.Offer(First.Cell is var (on, _) ? [.. all.Where(c => c.Sheet == on)] : all);
    }

    protected override string HintFor(string what) => Loc.Get(what == Result ? "Cases_PickResultHint" : "Goal_PickInput");

    protected override void Take(string what)
    {
        Problem = null;
        if (what == Result)
        {
            if (Editor.FormulaOf(Book.Sheet, Active) is null)
            {
                Problem = Loc.F("refused.goalNoFormula", Active);
                return;
            }
            if (_hasSecond)
            {
                _results.Clear();
            }
            if (!_results.Contains((Book.Sheet, Active)) && _results.Count < WhatIfTable.MostResults)
            {
                _results.Add((Book.Sheet, Active));
            }
            ReadInputs(_results.Count == 1);
        }
        else if (Editor.FormulaOf(Book.Sheet, Active) is not null)
        {
            Problem = Loc.F("refused.goalFormula", Active);
            return;
        }
        else
        {
            (what == One ? First : Second).Set(Book.Sheet, Active);
            ReadInputs(false);
        }
        Changed();
    }

    // ---- 4. Where ----

    public bool IsBeside
    {
        get => !_isHere;
        set => IsHere = !value;
    }

    /// <summary>At the selected cell.</summary>
    public bool IsHere
    {
        get => _isHere;
        set
        {
            if (Set(ref _isHere, value))
            {
                Changed();
            }
        }
    }

    public string BesideText => Plan(false) is { } plan ? Loc.F("WhatIf_Beside", A1.Range(plan.Area)) : Loc.Get("WhatIf_BesideAny");

    public string HereText => Plan(true) is { } plan ? Loc.F("WhatIf_Here", A1.Range(plan.Area)) : Loc.F("WhatIf_HereAny", Active);

    /// <summary>What stands in the way at the selected cell, or what makes the table say nothing.</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    private Sheet? Home => First.Cell?.Sheet;

    /// <summary>The table as it is described; null as long as something is missing.</summary>
    private WhatIfTable? Plan(bool here)
    {
        if (_results.Count == 0 || First is not { Cell: var (home, one), Values: { } down } || _hasSecond && (Second is not { Cell: var (on, _), Values: not null } || on != home) || here && home != Book.Sheet)
        {
            return null;
        }
        string Label(Sheet sheet, CellPos at) => CellWords.Label(sheet, at) is { Length: > 0 } label ? label : at.ToString();
        var plan = new WhatIfTable([.. _results.Take(_hasSecond ? 1 : _results.Count).Select(r => new WhatIfResult(r.Sheet == home ? null : r.Sheet.Name, r.At, Label(r.Sheet, r.At)))],
            new WhatIfInput(one, Label(home, one), down), _hasSecond ? new WhatIfInput(Second.Cell!.Value.At, Label(home, Second.Cell.Value.At), Second.Values!) : null, here ? Active : default);
        return here ? plan : plan with { At = Book.PlaceBeside(home, plan.Area.Cols) };
    }

    private (long, string)? _asked;
    private IReadOnlyList<string> _idle = [];

    /// <summary>Something else is wanted: what is said about it is worked out anew.</summary>
    private void Changed()
    {
        Problem = null;
        var warnings = new List<string>();
        if (_results.Count > 0 && First.Cell is var (home, one))
        {
            // Which results do not depend on the number at all. Asked once for each choice.
            var question = string.Join('|', _results.Select(r => r.Sheet.Name + r.At)) + ">" + home.Name + one + (_hasSecond && Second.Cell is var (other, two) ? "+" + other.Name + two : "");
            if (_asked != (Editor.Book.Calculator.Version, question))
            {
                var results = _results.ToList();
                List<(Sheet Sheet, CellPos At)> numbers = [(home, one)];
                if (_hasSecond && Second.Cell is { } second && second != First.Cell)
                {
                    numbers.Add(second);
                }
                var idle = Book.FindOut(() => (from n in numbers from r in results where !Editor.Matters(n.Sheet, n.At, r.Sheet, r.At) select (Number: n, Result: r)).ToList()) ?? [];
                _idle = [.. idle.Select(i => Loc.F("Goal_NoEffect", CellWords.Place(Book.Sheet, i.Result.Sheet, i.Result.At), CellWords.Place(Book.Sheet, i.Number.Sheet, i.Number.At)))];
                _asked = (Editor.Book.Calculator.Version, question);
            }
            warnings.AddRange(_idle);
        }
        if (_hasSecond && Second.Cell is { } b && b == First.Cell)
        {
            warnings.Add(Loc.Get("refused.whatSame"));
        }
        else if (_hasSecond && Second.Cell is var (elsewhere, _) && Home is { } main && elsewhere != main)
        {
            warnings.Add(Loc.F("WhatIf_TwoSheets", main.Name));
        }
        if (_isHere && Home is { } sheet)
        {
            if (sheet != Book.Sheet)
            {
                warnings.Add(Loc.F("WhatIf_WrongSheet", sheet.Name));
            }
            else if (Plan(true) is { } plan && Editor.FilledIn(sheet, plan.Area) is > 0 and var filled)
            {
                warnings.Add(Loc.F("Gather_Taken", A1.Range(plan.Area), filled));
            }
        }
        Warnings = warnings;
        RaiseAll();
        First.Said();
        Second.Said();
    }

    private async Task MakeAsync()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        Changed();
        if (_results.Count == 0 || !First.IsSet || _hasSecond && !Second.IsSet)
        {
            Problem = Loc.Get(_results.Count == 0 ? "WhatIf_WhichResult" : "WhatIf_WhichNumber");
            return;
        }
        if (First.Values is null || _hasSecond && Second.Values is null)
        {
            Problem = First.Values is null ? First.ValuesText : Second.ValuesText;
            return;
        }
        if (Plan(_isHere) is not { } plan || Home is not { } sheet)
        {
            // The warning above says why.
            Problem = Warnings.Count > 0 ? Warnings[^1] : null;
            return;
        }
        var overwrite = false;
        if (Editor.FilledIn(sheet, plan.Area) is > 0 and var filled)
        {
            var position = Editor.Book.History.Position;
            if (await Book.Shell.AskAsync(Loc.Get("Gather_AskTitle"), Loc.F("WhatIf_AskText", sheet.Name, A1.Range(plan.Area), filled), [Loc.Get("Gather_AskGo")]) != 0 || Editor.Book.History.Position != position)
            {
                return;
            }
            overwrite = true;
        }
        if (!Book.Do(() => Editor.MakeWhatIfTable(sheet, plan, overwrite)))
        {
            return;
        }
        Book.ClosePanel();
        Book.GoTo(sheet, plan.Area);
        Book.FitNumbers(plan.Area with { Row1 = plan.Area.Row1 + 1 });
        Book.Shell.ShowToast(Loc.Get(Editor.HasTablesBehind ? "WhatIf_DoneBehind" : "WhatIf_Done"));
    }

    // ---- The sheet changes under the panel ----

    public override void PlaceChanged()
    {
        if (_isNew && Table is null)
        {
            // Back at a table later, it is told about again.
            _isNew = false;
        }
        if (_isHere)
        {
            Changed();
        }
        Read();
    }

    public override void ContentChanged()
    {
        if (_known == Editor.Book.History.Position)
        {
            return;
        }
        _results.RemoveAll(r => !Editor.Book.Sheets.Contains(r.Sheet) || Editor.FormulaOf(r.Sheet, r.At) is null);
        foreach (var n in new[] { First, Second })
        {
            if (n.Cell is var (sheet, at) && (!Editor.Book.Sheets.Contains(sheet) || Editor.FormulaOf(sheet, at) is not null))
            {
                n.Clear();
            }
        }
        ReadInputs(false);
        Changed();
        Read();
    }

    public override void SheetChanged()
    {
        ReadInputs(false);
        Changed();
        Read();
    }

    public override void LanguageChanged()
    {
        _asked = null;
        ReadInputs(false);
        Changed();
        Read();
    }
}
