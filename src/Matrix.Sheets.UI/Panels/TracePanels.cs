// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>Cells a panel shows on the sheet.</summary>
/// <param name="Area">Which.</param>
/// <param name="IsSource">What is read; otherwise it is what is worked out from it.</param>
public readonly record struct TraceMark(Area Area, bool IsSource);

/// <summary>A panel that shows on the sheet where a number comes from.</summary>
public interface ITraces
{
    /// <summary>The cell the arrows lead to and begin at; null for frames alone.</summary>
    (Sheet Sheet, CellPos At)? Middle { get; }

    IReadOnlyList<TraceMark> MarksOn(Sheet sheet);
}

/// <summary>A place in the list: what it is called, and what stands there.</summary>
public sealed record TraceItem(Sheet Sheet, Area Area, string Where, string What)
{
    /// <summary>For those who hear it.</summary>
    public string Spoken => Loc.F("Trace_GoTo", Where, What);
}

/// <summary>What the panels that follow a formula from cell to cell have in common: they are about the active cell, and one can go back the way one came.</summary>
public abstract class FollowPanel : PanelViewModel, ITraces
{
    public override bool WorksTogether => true;

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Stack<(Sheet Sheet, CellPos At)> _way;

    protected FollowPanel(WorkbookViewModel book, string titleKey, FollowPanel? before)
        : base(book, titleKey)
    {
        _way = before?._way ?? new();
        BackCommand = new RelayCommand(Back, () => CanGoBack);
        GoCommand = new RelayCommand(i => Follow(((TraceItem)i!).Sheet, ((TraceItem)i).Area));
        _timer.Tick += (_, _) =>
        {
            if (!Book.Shell.IsAway)
            {
                Look();
            }
        };
    }

    public ICommand BackCommand { get; }

    public ICommand GoCommand { get; }

    /// <summary>The cell it is about: the active one, or the first of those merged with it.</summary>
    protected (Sheet Sheet, CellPos At)? Cell { get; private set; }

    public (Sheet Sheet, CellPos At)? Middle => Cell;

    public abstract IReadOnlyList<TraceMark> MarksOn(Sheet sheet);

    public override bool StartsAtTop => true;

    public override bool ShowsTop => true;

    /// <summary>"D5 – Total".</summary>
    public string Where => Cell is not var (sheet, at) ? "" : CellWords.Place(Book.Sheet, sheet, at) + (CellWords.Label(sheet, at) is { Length: > 0 } label ? " – " + label : "");

    public string Shows => Cell is var (sheet, at) ? CellWords.Value(sheet, at) : "";

    public bool HasCell => Cell is not null;

    public bool IsNoSheet => Cell is null;

    // ---- From cell to cell ----

    public bool CanGoBack => _way.Count > 0;

    public string BackText => _way.TryPeek(out var last) ? Loc.F("Trace_Back", CellWords.Place(Book.Sheet, last.Sheet, last.At)) : "";

    protected void Follow(Sheet sheet, Area area)
    {
        if (!Book.FinishTyping() || !Book.Book.Sheets.Contains(sheet))
        {
            return;
        }
        var (from, had) = (Cell, Book.SheetView.IsInPanel);
        Book.GoTo(sheet, area);
        if (Book.Sheet != sheet)
        {
            // It is hidden; that has been said.
            return;
        }
        if (from is { } was && was != (sheet, area.TopLeft))
        {
            _way.Push(was);
        }
        Look();
        Book.SheetView.PanelAnew(had);
    }

    private void Back()
    {
        while (_way.TryPop(out var last))
        {
            if (!Book.Book.Sheets.Contains(last.Sheet))
            {
                continue;
            }
            if (Book.FinishTyping())
            {
                var had = Book.SheetView.IsInPanel;
                Book.GoTo(last.Sheet, last.Sheet.MergeAt(last.At.Row, last.At.Col) ?? Area.Of(last.At.Row, last.At.Col));
                Look();
                Book.SheetView.PanelAnew(had);
            }
            else
            {
                _way.Push(last);
            }
            return;
        }
    }

    // ---- The sheet changes under the panel ----

    /// <summary>Takes over what is true now.</summary>
    protected void Look()
    {
        _timer.Stop();
        var before = Cell;
        Cell = Book.IsWorksheet ? (Book.Sheet, Editor.Owner(Book.Sheet, Book.Place.Active)) : null;
        Read();
        RaiseAll();
        if (before != Cell && before is not null && !Book.SheetView.IsInPanel)
        {
            Book.SheetView.PanelAnew(false);
        }
        Book.SheetView.Grid.RedrawOverlay();
    }

    protected abstract void Read();

    /// <summary>Who holds an arrow key down is not waited for at every cell.</summary>
    public override void PlaceChanged()
    {
        _timer.Stop();
        _timer.Start();
    }

    public override void ContentChanged() => Look();

    public override void SheetChanged() => Look();

    public override void LanguageChanged() => Look();

    public override void Closed()
    {
        _timer.Stop();
        Book.SheetView.Grid.RedrawOverlay();
    }
}

/// <summary>"Where does this number come from?" The cells a formula reads and those that read its result, in lists and with arrows on the sheet; and what an error is due to.</summary>
public sealed class TracePanel : FollowPanel
{
    private const int MostShown = 50;
    private const int MostAdded = 20_000;

    private IReadOnlyList<TraceSource> _sources = [];
    private IReadOnlyList<(Sheet Sheet, int Row, int Col)> _users = [];
    private int _allUsers;
    private bool _elsewhere;

    public TracePanel(WorkbookViewModel book, FollowPanel? before = null)
        : base(book, "Trace_Title", before)
    {
        StepsCommand = new RelayCommand(() => Book.Open(new StepsPanel(Book, this)), () => HasFormula);
        OriginCommand = new RelayCommand(() => Follow(Origin!.Sheet, Origin.Area), () => Origin is not null);
        Look();
    }

    public ICommand StepsCommand { get; }

    /// <summary>Goes to where an error comes from.</summary>
    public ICommand OriginCommand { get; }

    /// <summary>As it is typed; empty where there is none to be seen.</summary>
    public string Formula { get; private set; } = "";

    public bool HasFormula => Formula.Length > 0;

    /// <summary>What there is to say of a cell without a formula that can be seen.</summary>
    public string? State { get; private set; }

    /// <summary>What went wrong, in words.</summary>
    public string? Fault { get; private set; }

    public TraceItem? Origin { get; private set; }

    public bool HasOrigin => Origin is not null;

    public string OriginText => Origin is { } o ? Loc.F("Trace_Origin", o.Where) : "";

    public IReadOnlyList<TraceItem> Sources { get; private set; } = [];

    public IReadOnlyList<TraceItem> Users { get; private set; } = [];

    public bool HasSources => Sources.Count > 0;

    /// <summary>What the list of sources leaves out.</summary>
    public string? SourcesNote { get; private set; }

    public string? UsersNote { get; private set; }

    /// <summary>Somewhere there are formulas that are not to be seen: the lists do not tell of them.</summary>
    public bool IsPartial { get; private set; }

    public override IReadOnlyList<TraceMark> MarksOn(Sheet sheet) => [.. _sources.Where(s => s.Sheet == sheet).Take(MostShown).Select(s => new TraceMark(s.Area, true)), .. _users.Where(u => u.Sheet == sheet).Select(u => new TraceMark(sheet.MergeAt(u.Row, u.Col) ?? Area.Of(u.Row, u.Col), false))];

    protected override void Read()
    {
        (Formula, State, Fault, Origin, SourcesNote, UsersNote) = ("", null, null, null, null, null);
        (_sources, _users, _allUsers, _elsewhere, Sources, Users) = ([], [], 0, false, [], []);
        if (Cell is not var (sheet, at))
        {
            return;
        }
        IsPartial = Editor.HasHiddenFormulas;
        var value = sheet.ValueAt(at.Row, at.Col);
        if (Editor.FormulaOf(sheet, at) is not { } place)
        {
            State = value.IsEmpty ? Loc.Get("Trace_Empty") : Loc.Get(Book.IsInPivot ? "Trace_Pivot" : "Trace_Typed");
        }
        else if (Editor.IsHiddenAt(sheet, at.Row, at.Col))
        {
            State = Loc.Get("Trace_Hidden");
        }
        else
        {
            Formula = CellWords.Short(Editor.EditText(sheet, place.Row, place.Col), 400);
            State = place == at ? null : Loc.F("Trace_Spilled", place);
            _sources = Editor.SourcesOf(sheet, at.Row, at.Col, out _elsewhere);
            Sources = [.. _sources.Take(MostShown).Select(s => ItemOf(s.Sheet, s.Area, s.Name))];
            SourcesNote = Join(_sources.Count > MostShown ? Loc.F("Trace_More", _sources.Count - MostShown) : null, _elsewhere ? Loc.F("Trace_Elsewhere", string.Join(", ", Editor.OthersOf(sheet, at.Row, at.Col).Take(5).Select(n => LinkTarget.Readable(n, 60)))) : null, _sources.Count == 0 && !_elsewhere ? Loc.Get("Trace_NoSources") : null);
        }
        (_users, _allUsers) = Editor.UsersOf(sheet, at.Row, at.Col, MostShown);
        Users = [.. _users.Select(u => ItemOf(u.Sheet, Area.Of(u.Row, u.Col), null))];
        UsersNote = _allUsers > _users.Count ? Loc.F("Trace_More", _allUsers - _users.Count) : _allUsers == 0 ? Loc.Get("Trace_NoUsers") : null;
        if (value.IsError)
        {
            var origin = Editor.OriginOfError(sheet, at.Row, at.Col);
            Fault = Loc.Get(FaultOf(value.Error)) + (origin is null && Editor.FormulaOf(sheet, at) is not null && !Editor.IsHiddenAt(sheet, at.Row, at.Col) ? " " + Loc.Get("Trace_FaultHere") : "");
            Origin = origin is var (s, r, c) ? ItemOf(s, Area.Of(r, c), null) : null;
        }
    }

    /// <summary>The text that says what an error means, and what can be done.</summary>
    internal static string FaultOf(ErrorCode error) => error switch
    {
        ErrorCode.Div0 => "Fault_Div0",
        ErrorCode.Value => "Fault_Value",
        ErrorCode.Ref => "Fault_Ref",
        ErrorCode.Name => "Fault_Name",
        ErrorCode.Num => "Fault_Num",
        ErrorCode.NA => "Fault_NA",
        ErrorCode.Null => "Fault_Null",
        ErrorCode.Spill => "Fault_Spill",
        ErrorCode.Circular => "Fault_Circular",
        _ => "Fault_Other",
    };

    private static string? Join(params string?[] said) => string.Join(" ", said.Where(s => s is not null)) is { Length: > 0 } all ? all : null;

    private TraceItem ItemOf(Sheet sheet, Area area, string? name)
    {
        var where = CellWords.Place(Book.Sheet, sheet, area);
        where = name is null ? where : $"{CellWords.Short(name, 60)} ({where})";
        if (area.IsSingle || sheet.MergeAt(area.Row1, area.Col1) == area)
        {
            var label = CellWords.Label(sheet, area.TopLeft);
            return new TraceItem(sheet, area, where, label.Length > 0 ? $"{label}: {CellWords.Value(sheet, area.TopLeft)}" : CellWords.Value(sheet, area.TopLeft));
        }
        return new TraceItem(sheet, area, where, Sum(sheet, area));
    }

    /// <summary>What stands in many cells, in short: how many numbers, and what they add up to.</summary>
    private static string Sum(Sheet sheet, Area area)
    {
        var (numbers, others, sum) = (0, 0, 0.0);
        CellPos? first = null;
        foreach (var (row, col, _) in sheet.Cells.In(area).Take(MostAdded + 1))
        {
            if (numbers + others == MostAdded)
            {
                return Loc.F("Trace_ManyCells", MostAdded);
            }
            var v = sheet.ValueAt(row, col);
            if (v.IsNumber)
            {
                (numbers, sum, first) = (numbers + 1, sum + v.Number, first ?? new CellPos(row, col));
            }
            else if (!v.IsEmpty)
            {
                others++;
            }
        }
        return numbers == 0 ? others == 0 ? Loc.Get("Cell_Empty") : Loc.F("Trace_Texts", others)
            : Loc.F("Trace_Sum", numbers, double.IsFinite(sum) ? CellWords.Value(sheet, first!.Value, sum) : "…") + (others > 0 ? ", " + Loc.F("Trace_Texts", others) : "");
    }
}

/// <summary>A step that has been made, in one line.</summary>
public sealed record StepLine(int Number, string Text);

/// <summary>The formula of the active cell worked out a part at a time, as one would do it on paper.</summary>
public sealed class StepsPanel : FollowPanel
{
    private const int Around = 140;
    private const int MostOfPart = 260;

    private FormulaSteps? _steps;
    private int _at;
    private string _read = "";
    private long _position = -1;

    public StepsPanel(WorkbookViewModel book, FollowPanel? before = null)
        : base(book, "Steps_Title", before)
    {
        NextCommand = new RelayCommand(() => Move(CanGoOn ? _at + 1 : 0), () => HasSteps);
        PreviousCommand = new RelayCommand(() => Go(_at - 1), () => _at > 0);
        LastCommand = new RelayCommand(() => Go(int.MaxValue), () => CanGoOn);
        CellCommand = new RelayCommand(() => Follow(Step!.Cell!.Value.Sheet, Area.Of(Step.Cell.Value.Row, Step.Cell.Value.Col)), () => HasCellOfStep);
        TraceCommand = new RelayCommand(() => Book.Open(new TracePanel(Book, this)));
        Look();
    }

    /// <summary>The next one; at the end from the beginning again.</summary>
    public ICommand NextCommand { get; }

    public string NextText => Loc.Get(IsAtEnd ? "Steps_Again" : "Steps_Next");

    public ICommand PreviousCommand { get; }

    /// <summary>All that is left at once.</summary>
    public ICommand LastCommand { get; }

    /// <summary>Goes to the cell this step looks at, to go on there.</summary>
    public ICommand CellCommand { get; }

    public ICommand TraceCommand { get; }

    public override ICommand? DefaultCommand => NextCommand;

    /// <summary>Why there are no steps.</summary>
    public string? Problem { get; private set; }

    public bool HasSteps => _steps is not null;

    /// <summary>The step that is shown; null at the end, when only the result is left.</summary>
    private FormulaStep? Step => _steps is { } s && _at < s.Steps.Count ? s.Steps[_at] : null;

    public bool CanGoOn => Step is not null;

    public bool IsAtEnd => HasSteps && !CanGoOn;

    public string Count => _steps is not { } s ? "" : Step is null ? Loc.Get("Steps_End") : s.IsDone ? Loc.F("Steps_CountOf", _at + 1, s.Steps.Count) : Loc.F("Steps_Count", _at + 1);

    // ---- The formula, with the part that is worked out marked ----

    public string Before => Step is { } s ? (s.Start > Around ? "…" : "") + s.Text[Whole(s.Text, Math.Max(0, s.Start - Around))..s.Start] : "";

    public string Part => Step is { } s ? CellWords.Short(s.Part, MostOfPart) : _steps is { } all ? CellWords.Short(all.Text, MostOfPart) : "";

    public string After => Step is { } s && s.Text[(s.Start + s.Length)..] is var rest ? rest.Length > Around ? rest[..Whole(rest, Around)] + "…" : rest : "";

    /// <summary>Not between the two halves of a letter.</summary>
    private static int Whole(string text, int at) => at > 0 && at < text.Length && char.IsLowSurrogate(text[at]) ? at - 1 : at;

    // ---- What happens to it ----

    /// <summary>"B2*1.27 = 254".</summary>
    public string Result => Step is { } s ? Loc.F("Steps_Gives", CellWords.Short(s.Part, 120), CellWords.Short(s.Result, 200)) : HasSteps ? Loc.F("Steps_Result", Shows) : "";

    public string? Note => Step?.Note switch
    {
        StepNote.BranchTrue => Loc.Get("StepNote_BranchTrue"),
        StepNote.BranchFalse => Loc.Get("StepNote_BranchFalse"),
        StepNote.NoError => Loc.Get("StepNote_NoError"),
        StepNote.InsteadOfError => Loc.Get("StepNote_InsteadOfError"),
        StepNote.Unknown => Loc.Get("StepNote_Unknown"),
        // What the formula gives by itself is not what the cell can show.
        _ when IsAtEnd && Cell is var (sheet, at) && sheet.ValueAt(at.Row, at.Col) is { IsError: true, Error: ErrorCode.Spill or ErrorCode.Circular } v => Loc.Get(TracePanel.FaultOf(v.Error)),
        // Numbers out of another file that have not been read again, or something only Excel can work out.
        _ when IsAtEnd && Cell is var (sheet, at) && FormulaTrace.OwnerOf(sheet, at.Row, at.Col) is { CanCalculate: false } => Loc.F("StepNote_Kept", CellWords.Value(sheet, at)),
        _ => null,
    };

    /// <summary>What the function does.</summary>
    public string? Help => Step?.Function is { } f && FunctionHelp.Of(f).Text is { Length: > 0 } text ? $"{FunctionHelp.NameOf(f, Editor.Syntax.Hungarian)}: {text}" : null;

    public bool HasCellOfStep => Step?.Cell is not null;

    public string CellText => Step?.Cell is var (sheet, row, col) ? Loc.F(Editor.FormulaOf(sheet, new CellPos(row, col)) is null || Editor.IsHiddenAt(sheet, row, col) ? "Steps_LookAt" : "Steps_GoInto", CellWords.Place(Book.Sheet, sheet, Area.Of(row, col))) : "";

    /// <summary>The steps up to here.</summary>
    public ObservableCollection<StepLine> Lines { get; } = [];

    public bool HasLines => Lines.Count > 0;

    public override IReadOnlyList<TraceMark> MarksOn(Sheet sheet) => Step?.Cell is var (on, row, col) && on == sheet ? [new TraceMark(sheet.MergeAt(row, col) ?? Area.Of(row, col), true)] : [];

    protected override void Read()
    {
        var before = (Cell, _read, _at);
        (_steps, Problem, _at, _read) = (null, null, 0, "");
        if (Cell is var (sheet, at))
        {
            try
            {
                _steps = Editor.StepsOf(sheet, at.Row, at.Col);
                _read = sheet.Name + "!" + at + _steps.Formula;
            }
            catch (EditRefusedException e)
            {
                Problem = Loc.F(e.Key, e.Args);
            }
        }
        // The same formula with other numbers: one stays where one was.
        Move(_position >= 0 && _read == before._read ? before._at : 0);
        _position = Book.Book.History.Position;
    }

    /// <summary>A button that cannot be pressed any more must not keep the keyboard.</summary>
    private void Go(int to)
    {
        var had = Book.SheetView.IsInPanel;
        Move(to);
        if (had && (_at == 0 || IsAtEnd))
        {
            Book.SheetView.PanelAnew(true);
        }
    }

    private void Move(int to)
    {
        Lines.Clear();
        if (_steps is { } s)
        {
            // How many there are is known when it takes no time to find out; otherwise only the next one is worked out in advance.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!s.IsDone && (s.Steps.Count <= to || clock.ElapsedMilliseconds < 80) && s.Next())
            {
            }
            _at = Math.Clamp(to, 0, s.Steps.Count);
            for (var i = 0; i < _at; i++)
            {
                Lines.Add(new StepLine(i + 1, Loc.F("Steps_Gives", CellWords.Short(s.Steps[i].Part, 80), CellWords.Short(s.Steps[i].Result, 80))));
            }
        }
        RaiseAll();
        Book.SheetView.Grid.RedrawOverlay();
    }
}
