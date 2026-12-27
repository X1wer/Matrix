// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A number the result depends on.</summary>
public sealed record InputChoice(Sheet Sheet, CellPos At, string Text)
{
    public override string ToString() => Text;
}

/// <summary>
/// "What must this number be for that result?" Three questions, one under the other; the answer is a sentence, and nothing is written into the sheet before the user says so.
/// </summary>
public sealed class GoalPanel : TakesCellsPanel
{
    private const int MostInputs = 40;
    private const string Target = "target";
    private const string Input = "input";

    private (Sheet Sheet, CellPos At)? _target;
    private (Sheet Sheet, CellPos At)? _changing;
    private GoalSearch? _found;
    private long _answeredAt;
    private string _goal = "";
    private string? _problem;
    private string? _answer;

    public GoalPanel(WorkbookViewModel book)
        : base(book, "Goal_Title")
    {
        SearchCommand = new AsyncCommand(SearchAsync, () => _target is not null);
        SetCommand = new AsyncCommand(() => SetAsync(false), () => CanSet);
        KeepCommand = new RelayCommand(Forget);
        if (Book.IsWorksheet)
        {
            var at = Editor.Owner(Book.Sheet, Book.Place.Active);
            if (Editor.FormulaOf(Book.Sheet, at) is not null)
            {
                SetTarget(Book.Sheet, at);
            }
            else if (Book.Sheet.ValueAt(at.Row, at.Col).IsNumber)
            {
                _changing = (Book.Sheet, at);
            }
        }
        ReadInputs();
    }

    public ICommand SearchCommand { get; }

    public ICommand SetCommand { get; }

    public ICommand KeepCommand { get; }

    public override ICommand? DefaultCommand => CanSet ? null : SearchCommand;

    // ---- 1. Which result ----

    public bool HasTarget => _target is not null;

    public string TargetText => _target is var (sheet, at) ? CellWords.Choice(Book.Sheet, sheet, at) : Loc.Get("Goal_NoTarget");

    /// <summary>The selected cell could be it.</summary>
    public bool OffersTarget => IsOverSheet || Book.IsWorksheet && Editor.FormulaOf(Book.Sheet, Active) is not null && _target != (Book.Sheet, Active);

    public string TakeTarget => IsOverSheet ? Loc.Get("Check_Pick") : Loc.F("Goal_Take", ActiveText);

    // ---- 2. How much ----

    /// <summary>As typed.</summary>
    public string Goal
    {
        get => _goal;
        set
        {
            if (Set(ref _goal, value))
            {
                Forget();
            }
        }
    }

    // ---- 3. Which number ----

    public IReadOnlyList<InputChoice> Inputs { get; private set; } = [];

    public InputChoice? Chosen
    {
        get => _changing is var (sheet, at) ? Inputs.FirstOrDefault(i => i.Sheet == sheet && i.At == at) : null;
        set
        {
            if (value is not null && _changing != (value.Sheet, value.At))
            {
                _changing = (value.Sheet, value.At);
                Forget();
                Raise(nameof(Chosen));
            }
        }
    }

    public bool HasInputs => Inputs.Count > 0;

    /// <summary>Why there is nothing to choose from.</summary>
    public string? NoInputs => HasInputs || _target is null ? null : Loc.Get(_isLocked ? "Goal_InputsLocked" : "Goal_NoInputs");

    private bool _isLocked;

    public bool OffersInput => IsOverSheet || Book.IsWorksheet && Editor.FormulaOf(Book.Sheet, Active) is null && _changing != (Book.Sheet, Active);

    public string TakeInput => IsOverSheet ? Loc.Get("Check_Pick") : Loc.F("Goal_Take", ActiveText);

    private CellPos Active => Editor.Owner(Book.Sheet, Book.Place.Active);

    private string ActiveText => Book.IsWorksheet ? A1.Cell(Active.Row, Active.Col) : "";

    protected override string HintFor(string what) => Loc.Get(what == Target ? "Goal_PickTarget" : "Goal_PickInput");

    protected override void Take(string what)
    {
        Forget();
        if (what == Target)
        {
            if (Editor.FormulaOf(Book.Sheet, Active) is null)
            {
                Problem = Loc.F("refused.goalNoFormula", Active);
                return;
            }
            SetTarget(Book.Sheet, Active);
        }
        else if (Editor.FormulaOf(Book.Sheet, Active) is not null)
        {
            Problem = Loc.F("refused.goalFormula", Active);
            return;
        }
        else
        {
            _changing = (Book.Sheet, Active);
        }
        ReadInputs();
    }

    private void SetTarget(Sheet sheet, CellPos at)
    {
        _target = (sheet, at);
        // One chosen for another result is no answer to this one; the only number there is need not be chosen.
        var inputs = Editor.InputsOf(sheet, at.Row, at.Col, MostInputs).Where(i => Editor.MayWrite(i.Sheet, new CellPos(i.Row, i.Col))).ToList();
        if (_changing is not var (on, input) || !inputs.Contains((on, input.Row, input.Col)))
        {
            _changing = inputs is [var only] ? (only.Sheet, new CellPos(only.Row, only.Col)) : null;
        }
    }

    private void ReadInputs()
    {
        var all = _target is var (sheet, at) ? Editor.InputsOf(sheet, at.Row, at.Col, MostInputs).Select(i => (i.Sheet, At: new CellPos(i.Row, i.Col))).ToList() : [];
        var open = all.Where(i => Editor.MayWrite(i.Sheet, i.At)).ToList();
        _isLocked = all.Count > 0;
        if (_changing is { } own && !open.Contains(own))
        {
            open.Insert(0, own);
        }
        Inputs = [.. open.Select(i => new InputChoice(i.Sheet, i.At, CellWords.Choice(Book.Sheet, i.Sheet, i.At)))];
    }

    // ---- The search ----

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    /// <summary>What has come out, in a sentence.</summary>
    public string? Answer { get => _answer; private set => Set(ref _answer, value); }

    /// <summary>There is a value that can be written into the sheet.</summary>
    public bool CanSet => _found is { Value: not null, End: not GoalEnd.Already, IsOutdated: false };

    public string SetText => _found is { Value: not null } f ? Loc.F("Goal_Write", CellWords.Place(Book.Sheet, f.On, f.Changing)) : "";

    private void Forget()
    {
        (_found, Problem, Answer) = (null, null, null);
        Raise(nameof(CanSet));
        Raise(nameof(SetText));
    }

    private async Task SearchAsync()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        Forget();
        if (_target is not var (sheet, at))
        {
            Problem = Loc.Get("Goal_NoTarget");
            return;
        }
        if (!InputParser.TryNumber(Goal.Trim(), Book.Book.Culture, Book.Book.Date1904, out var goal))
        {
            Problem = Goal.Trim().Length == 0 ? Loc.Get("Goal_HowMuch") : Loc.F("Goal_NotANumber", CellWords.Short(Goal.Trim(), 60));
            return;
        }
        if (_changing is not var (on, input))
        {
            Problem = Loc.Get("Goal_WhichInput");
            return;
        }
        GoalSearch search;
        try
        {
            search = Editor.SeekGoal(sheet, at, goal, on, input);
        }
        catch (EditRefusedException e)
        {
            Problem = Loc.F(e.Key, e.Args);
            return;
        }
        var isDone = await Book.Shell.InPiecesAsync(search.Next, () => Loc.F("Goal_Busy", search.Tries));
        if (search.IsOutdated)
        {
            return;
        }
        _found = search;
        _answeredAt = Book.Book.History.Position;
        Answer = Tell(search, isDone);
        RaiseAll();
    }

    private string Tell(GoalSearch s, bool isDone)
    {
        string target = CellWords.Place(Book.Sheet, s.Sheet, s.Target), input = CellWords.Place(Book.Sheet, s.On, s.Changing);
        if (s.End == GoalEnd.NoEffect)
        {
            return Loc.F("Goal_NoEffect", target, input);
        }
        if (s.Value is not { } value)
        {
            return Loc.F(isDone ? "Goal_NoNumber" : "Goal_Stopped", target, input);
        }
        string of = CellWords.Value(s.On, s.Changing, value), gives = CellWords.Value(s.Sheet, s.Target, s.Result);
        return s.End switch
        {
            GoalEnd.Already => Loc.F("Goal_Already", target, gives),
            GoalEnd.Found => Loc.F("Goal_Found", input, of, target, gives),
            GoalEnd.Nearest => Loc.F("Goal_Nearest", CellWords.Value(s.Sheet, s.Target, s.Goal), input, of, target, gives),
            GoalEnd.OutOfTime => Loc.F("Goal_OutOfTime", input, of, target, gives),
            _ => Loc.F("Goal_StoppedNear", input, of, target, gives),
        };
    }

    private async Task SetAsync(bool accept)
    {
        if (_found is not { Value: { } value } found)
        {
            return;
        }
        try
        {
            if (!Book.Do(() => Editor.SetGoal(found, accept)))
            {
                return;
            }
        }
        catch (CheckFailedException e)
        {
            var said = CheckText.Problem(Editor, e.Sheet, e.Check, e.At, titled: e.Check.Level == CheckLevel.Ask);
            switch (e.Check.Level)
            {
                case CheckLevel.Tell:
                    await SetAsync(true);
                    Book.Shell.ShowToast(said);
                    return;
                case CheckLevel.Ask:
                    if (await Book.Shell.AskAsync(e.Check.ProblemTitle.Length > 0 ? e.Check.ProblemTitle : Loc.Get("Check_AskTitle"), said, [Loc.Get("Goal_WriteAnyway")]) == 0 && !found.IsOutdated)
                    {
                        await SetAsync(true);
                    }
                    return;
                default:
                    Problem = said;
                    return;
            }
        }
        Book.Widen(found.On, found.Changing);
        _found = null;
        _answeredAt = Book.Book.History.Position;
        Problem = null;
        Answer = Loc.F("Goal_Written", CellWords.Place(Book.Sheet, found.On, found.Changing), CellWords.Value(found.On, found.Changing, value), CellWords.Place(Book.Sheet, found.Sheet, found.Target), CellWords.Value(found.Sheet, found.Target));
        ReadInputs();
        RaiseAll();
    }

    // ---- The sheet changes under the panel ----

    public override void ContentChanged()
    {
        if (_answeredAt != Book.Book.History.Position)
        {
            Forget();
        }
        if (_target is var (sheet, at) && (!Book.Book.Sheets.Contains(sheet) || Editor.FormulaOf(sheet, at) is null))
        {
            _target = null;
        }
        if (_changing is var (on, _) && !Book.Book.Sheets.Contains(on))
        {
            _changing = null;
        }
        ReadInputs();
        RaiseAll();
    }

    public override void LanguageChanged()
    {
        Forget();
        ReadInputs();
        RaiseAll();
    }

    public override void SheetChanged()
    {
        ReadInputs();
        RaiseAll();
    }
}
