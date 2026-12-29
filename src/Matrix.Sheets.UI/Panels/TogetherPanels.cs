// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A sheet with a box to tick.</summary>
public sealed class SheetTick(Sheet sheet, string text, bool isOn, bool canChange, Action<SheetTick> changed) : ObservableObject
{
    private bool _isOn = isOn;

    public Sheet Sheet { get; } = sheet;

    public string Text { get; } = text;

    /// <summary>False for the sheet in front, which is always one of them, and for one that cannot be.</summary>
    public bool CanChange { get; } = canChange;

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (Set(ref _isOn, value))
            {
                changed(this);
            }
        }
    }
}

/// <summary>Which sheets are worked on together. A tick counts at once; closing the panel leaves them together, and the bar above the sheet says so.</summary>
public sealed class TogetherPanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private bool _isReading;

    public TogetherPanel(WorkbookViewModel book)
        : base(book, "Together_Title")
    {
        AllCommand = new RelayCommand(() => Book.Join([.. Editor.Book.Sheets.Where(Editor.MayJoin)]), () => Sheets.Any(s => s is { CanChange: true, IsOn: false }));
        CopyCommand = new RelayCommand(Book.CopyToOthers, () => Book.IsTogether);
        PrintCommand = new RelayCommand(() => Book.ShowPrintPage(), () => Book.IsTogether);
        Read();
    }

    public override bool StartsAtTop => true;

    public ICommand AllCommand { get; }

    public ICommand ApartCommand => Book.ApartCommand;

    public ICommand CopyCommand { get; }

    public ICommand PrintCommand { get; }

    public ICommand GatherCommand => Book.GatherCommand;

    public IReadOnlyList<SheetTick> Sheets { get; private set; } = [];

    /// <summary>There is no other sheet that could be ticked.</summary>
    public bool IsAlone { get; private set; }

    public string CopyText => Loc.F("Together_Copy", A1.Range(Book.Place.Area));

    public bool IsTogether => Book.IsTogether;

    /// <summary>What is ticked follows the workbook: a sheet may have been hidden, or its tab pressed.</summary>
    internal void Read()
    {
        if (_isReading)
        {
            return;
        }
        var (front, together) = (Book.Sheet, Editor.Together);
        var now = Editor.Book.Sheets.Where(s => s is { IsWorksheet: true, State: SheetState.Visible }).Select(s =>
        {
            var may = Editor.MayJoin(s);
            var text = s == front ? Loc.F("Together_Front", s.Name) : may ? s.Name : Loc.F("Together_Locked", s.Name);
            return (Sheet: s, Text: text, IsOn: s == front && may || together.Contains(s), CanChange: may && s != front && Editor.MayJoin(front));
        }).ToList();
        _isReading = true;
        if (now.Select(n => (n.Sheet, n.Text, n.CanChange)).SequenceEqual(Sheets.Select(s => (s.Sheet, s.Text, s.CanChange))))
        {
            // The keyboard is on one of the boxes: they stay the same.
            foreach (var (tick, n) in Sheets.Zip(now))
            {
                tick.IsOn = n.IsOn;
            }
        }
        else
        {
            Sheets = [.. now.Select(n => new SheetTick(n.Sheet, n.Text, n.IsOn, n.CanChange, Changed))];
            Raise(nameof(Sheets));
        }
        _isReading = false;
        IsAlone = !now.Exists(n => n.CanChange);
        Raise(nameof(IsAlone));
        Raise(nameof(IsTogether));
        Raise(nameof(CopyText));
    }

    private void Changed(SheetTick tick)
    {
        if (_isReading)
        {
            return;
        }
        Book.Join([.. Editor.Together.Where(s => s != tick.Sheet), .. tick.IsOn ? [tick.Sheet] : (Sheet[])[]]);
        Read();
    }

    public override void PlaceChanged() => Raise(nameof(CopyText));

    public override void SheetChanged() => Read();

    public override void ContentChanged() => Read();

    public override void LanguageChanged()
    {
        Read();
        RaiseAll();
    }
}

/// <summary>A line of the result to be looked at before anything is written.</summary>
public sealed record GatherLine(string Name, string Result);

/// <summary>The numbers of several sheets on one. The program guesses which sheets and how; one press is enough when that is right.</summary>
public sealed class GatherPanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private readonly HashSet<Sheet> _chosen;
    private Option<TotalKind>? _kind;
    private GatherBy _by;
    private bool _isLive = true;
    private bool _isHere;
    private bool _isReading;
    private long _known = -1;

    /// <summary>The user has chosen what belongs together: that is not guessed again.</summary>
    private bool _isGiven;

    public GatherPanel(WorkbookViewModel book)
        : base(book, "Gather_Title")
    {
        GatherCommand = new RelayCommand(() => ShellHost.Watch(MakeAsync()), () => Result is { IsEmpty: false });
        AllCommand = new RelayCommand(() => Tick(true), () => Sheets.Any(s => !s.IsOn));
        NoneCommand = new RelayCommand(() => Tick(false), () => Sheets.Any(s => s.IsOn));
        _chosen = Book.IsTogether ? [.. Editor.Together] : [.. Book.FindOut(Editor.SheetsToGather) ?? []];
        ReadSheets();
        Work();
    }

    public override bool StartsAtTop => true;

    public override ICommand? DefaultCommand => GatherCommand;

    public ICommand GatherCommand { get; }

    public ICommand AllCommand { get; }

    public ICommand NoneCommand { get; }

    public IReadOnlyList<SheetTick> Sheets { get; private set; } = [];

    public bool HasSheets => Sheets.Count > 0;

    public bool HasNoSheets => !HasSheets;

    internal Gathered? Result { get; private set; }

    private GatherPlan Plan => new([.. Editor.Book.Sheets.Where(_chosen.Contains)], _by, Kind!.Value, _isLive) { NamesFrom = _namesFrom };

    private string? _namesFrom;

    /// <summary>The columns the names of the rows can be taken from; there is only a choice when there are several.</summary>
    public IReadOnlyList<string> NameChoices { get; private set; } = [];

    public bool HasNameChoices => _by == GatherBy.Labels && NameChoices.Count > 1;

    public string? NamesFrom
    {
        get => Result?.NamesFrom;
        set
        {
            if (value is not null && value != Result?.NamesFrom)
            {
                _namesFrom = value;
                Work();
            }
        }
    }

    private void ReadSheets()
    {
        var all = Book.FindOut(() => Editor.SheetsWithNumbers) ?? [];
        _chosen.RemoveWhere(s => !all.Contains(s));
        if (all.Select(s => (s, s.Name)).SequenceEqual(Sheets.Select(s => (s.Sheet, s.Text))))
        {
            return;
        }
        Sheets = [.. all.Select(s => new SheetTick(s, s.Name, _chosen.Contains(s), true, Changed))];
        Raise(nameof(Sheets));
        Raise(nameof(HasSheets));
        Raise(nameof(HasNoSheets));
    }

    private void Changed(SheetTick tick)
    {
        if (tick.IsOn)
        {
            _chosen.Add(tick.Sheet);
        }
        else
        {
            _chosen.Remove(tick.Sheet);
        }
        if (!_isReading)
        {
            Work();
        }
    }

    private void Tick(bool on)
    {
        _isReading = true;
        foreach (var s in Sheets)
        {
            s.IsOn = on;
        }
        _isReading = false;
        Work();
    }

    // ---- How ----

    public bool IsByPlace
    {
        get => _by == GatherBy.Place;
        set => SetBy(value ? GatherBy.Place : GatherBy.Labels);
    }

    public bool IsByLabels
    {
        get => _by == GatherBy.Labels;
        set => SetBy(value ? GatherBy.Labels : GatherBy.Place);
    }

    private void SetBy(GatherBy by)
    {
        if (by != _by || !_isGiven)
        {
            (_by, _isGiven) = (by, true);
            Work();
        }
    }

    public IReadOnlyList<Option<TotalKind>> KindChoices => [.. GatherPlan.Kinds.Select(k => new Option<TotalKind>(k, Loc.Get("GatherKind_" + k)))];

    public Option<TotalKind>? Kind
    {
        get => _kind ??= KindChoices[0];
        set
        {
            if (value is not null && value.Value != _kind?.Value)
            {
                _kind = value;
                Work();
            }
        }
    }

    public bool IsLive
    {
        get => _isLive;
        set
        {
            if (Set(ref _isLive, value))
            {
                Raise(nameof(IsDone));
                Work();
            }
        }
    }

    public bool IsDone
    {
        get => !_isLive;
        set => IsLive = !value;
    }

    // ---- Where to ----

    public bool IsNew
    {
        get => !_isHere;
        set => IsHere = !value;
    }

    /// <summary>At the selected cell of the sheet in front.</summary>
    public bool IsHere
    {
        get => _isHere;
        set
        {
            if (Set(ref _isHere, value))
            {
                Raise(nameof(IsNew));
                Raise(nameof(WhereText));
            }
        }
    }

    public string HereText => Loc.F("Gather_Here", Book.Sheet.Name, A1.Cell(Book.Place.Active.Row, Book.Place.Active.Col));

    /// <summary>What stands in the way at the selected cell; null when nothing does.</summary>
    public string? WhereText
    {
        get
        {
            if (!_isHere || Result is not { IsEmpty: false } result || !Book.IsWorksheet)
            {
                return null;
            }
            if (_chosen.Contains(Book.Sheet))
            {
                return Loc.F("refused.gatherSource", Book.Sheet.Name);
            }
            var area = Editor.AreaFor(result, Book.Place.Active);
            return Editor.FilledIn(Book.Sheet, area) is > 0 and var filled ? Loc.F("Gather_Taken", A1.Range(area), filled) : null;
        }
    }

    // ---- What comes out ----

    public string ResultText { get; private set; } = "";

    public IReadOnlyList<GatherLine> Lines { get; private set; } = [];

    /// <summary>What the user should know before: labels that do not belong together, sheets without a list.</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    public IReadOnlyList<string> Notes { get; private set; } = [];

    /// <summary>The result is worked out anew; nothing is written.</summary>
    private void Work()
    {
        _known = Editor.Book.History.Position;
        var (sheets, given) = (Plan.Sheets, _isGiven);
        string? problem = null;
        var (by, names) = (_by, _namesFrom);
        Result = null;
        if (sheets.Count > 0)
        {
            try
            {
                var plan = Plan;
                Result = Book.FindOut(() =>
                {
                    by = given ? plan.By : Editor.WayToGather(sheets);
                    var result = Editor.Gather(plan with { By = by });
                    if (result.IsEmpty && names is not null)
                    {
                        // Other sheets are ticked now, and none of them has the column that was chosen before.
                        names = null;
                        result = Editor.Gather(plan with { By = by, NamesFrom = null });
                    }
                    return result;
                });
            }
            catch (EditRefusedException e)
            {
                problem = WorkbookViewModel.Said(e);
            }
            (_by, _namesFrom) = (by, names);
        }
        if (Result is { NameColumns: { Count: > 0 } columns } && !columns.SequenceEqual(NameChoices))
        {
            NameChoices = columns;
        }
        var warnings = new List<string>();
        var notes = new List<string>();
        if (Result is { } r)
        {
            if (r.Shifted > 0)
            {
                warnings.Add(Loc.F("Gather_Shifted", r.Shifted, r.ShiftedExample));
            }
            if (r.LeftOut.Count > 0)
            {
                warnings.Add(Loc.F(_by == GatherBy.Labels ? "Gather_NoList" : "Gather_NoNumbers", string.Join(", ", r.LeftOut)));
            }
            if (r.OtherLists.Count > 0)
            {
                warnings.Add(Loc.F(r.OthersCanBeChosen ? "Gather_OtherLists" : "Gather_OtherListsOnly", string.Join("; ", r.OtherLists.Take(6)) + (r.OtherLists.Count > 6 ? "; …" : "")));
            }
            if (r.WithoutHeads.Count > 0)
            {
                warnings.Add(Loc.F("Gather_WithoutHeads", string.Join(", ", r.WithoutHeads)));
            }
            if (r.YearAt is { } year)
            {
                warnings.Add(Loc.F("Gather_Year", year));
            }
            if (r.BadNameAt is { } bad)
            {
                warnings.Add(Loc.F("Gather_BadName", bad));
            }
            if (r.TextNumbers > 0)
            {
                warnings.Add(Loc.F("Gather_TextNumbers", r.TextNumbers, r.TextNumberAt!));
            }
            if (r.DayAt is { } day)
            {
                warnings.Add(Loc.F("Gather_Day", day));
            }
            if (r.ErrorAt is { } wrong)
            {
                warnings.Add(Loc.F("Gather_Error", wrong));
            }
            if (r.Mixed > 0)
            {
                warnings.Add(Loc.F("Gather_Mixed", r.Mixed));
            }
            if (r.HasPercents && Kind!.Value == TotalKind.Sum)
            {
                warnings.Add(Loc.Get("Gather_Percents"));
            }
            if (r.WithoutNumbers.Count > 0)
            {
                notes.Add(Loc.F("Gather_WithoutNumbers", string.Join(", ", r.WithoutNumbers.Take(10))));
            }
            if (r.TotalRows.Count > 0)
            {
                notes.Add(Loc.F("Gather_TotalRows", string.Join(", ", r.TotalRows)));
            }
            if (r.Emptied > 0)
            {
                notes.Add(Loc.F("Gather_Emptied", r.Emptied));
            }
            if (r.HasFixed)
            {
                notes.Add(Loc.Get("Gather_Fixed"));
            }
        }
        ResultText = problem ?? (sheets.Count == 0 ? Loc.Get("Gather_Choose") : Result is null or { IsEmpty: true } ? Loc.Get(_by == GatherBy.Labels ? "refused.gatherNoLabels" : "refused.gatherNothing") : Loc.F("Gather_Result", sheets.Count - Result.LeftOut.Count, Result.Area.Rows, Result.Area.Cols));
        Lines = Result is { IsEmpty: false } ? [.. Result.Sample.Select(s => new GatherLine(s.Label.Length > 0 ? s.Label : Loc.Get("Gather_NoName"), string.Join("   ", s.Results.Where(x => x.Length > 0))))] : [];
        (Warnings, Notes) = (warnings, notes);
        RaiseAll();
    }

    private async Task MakeAsync()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        ReadAgain();
        if (Result is not { IsEmpty: false } result)
        {
            return;
        }
        var (plan, sheet, at) = (Plan, Book.Sheet, Book.Place.Active);
        var overwrite = false;
        if (_isHere)
        {
            var area = Editor.AreaFor(result, at);
            if (!_chosen.Contains(sheet) && Editor.FilledIn(sheet, area) is > 0 and var filled)
            {
                if (await Book.Shell.AskAsync(Loc.Get("Gather_AskTitle"), Loc.F("Gather_AskText", sheet.Name, A1.Range(area), filled), [Loc.Get("Gather_AskGo")]) != 0 || Book.Sheet != sheet)
                {
                    return;
                }
                overwrite = true;
            }
        }
        // The result is on one sheet: whatever comes next is meant for that one.
        Book.Leave(say: false);
        Sheet? made = null;
        var here = _isHere;
        if (Book.Do(() => made = Editor.Gather(plan, Loc.Get("Gather_Sheet"), here ? (sheet, at) : null, overwrite)))
        {
            var area = Editor.AreaFor(result, here ? at : result.Area.TopLeft);
            Book.ClosePanel();
            Book.GoTo(made!, area);
            Book.FitNumbers(area);
            Book.Shell.ShowToast(Loc.F(plan.IsLive ? "Gather_DoneLive" : "Gather_Done", plan.Sheets.Count, made!.Name));
        }
    }

    private void ReadAgain()
    {
        if (_known != Editor.Book.History.Position)
        {
            ReadSheets();
            Work();
        }
    }

    public override void PlaceChanged()
    {
        Raise(nameof(HereText));
        Raise(nameof(WhereText));
    }

    public override void SheetChanged() => PlaceChanged();

    public override void ContentChanged() => ReadAgain();

    public override void LanguageChanged()
    {
        _kind = KindChoices.First(k => k.Value == Kind!.Value);
        Work();
    }
}
