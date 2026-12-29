// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A case in the list.</summary>
public sealed class CaseItem(Case c, Action<CaseItem> choose) : ObservableObject
{
    private bool _isChosen;

    public string Name => c.Name;

    public string Comment => c.Comment.Trim();

    public bool IsChosen
    {
        get => _isChosen;
        set
        {
            if (Set(ref _isChosen, value) && value)
            {
                choose(this);
            }
        }
    }
}

/// <summary>A cell and what is said about it: what it holds now and what it would, or what comes out.</summary>
/// <param name="At">The cell.</param>
/// <param name="Where">"B1 – Interest".</param>
/// <param name="What">"5% → 3%".</param>
/// <param name="IsNew">It would hold something else.</param>
/// <param name="CanRemove">It can be taken from the list.</param>
public sealed record CaseLine(CellPos At, string Where, string What, bool IsNew, bool CanRemove = false)
{
    public string RemoveText => Loc.F("Cases_Forget", Where);
}

/// <summary>A cell of the case that is being written, with its value as one types it.</summary>
public sealed class CaseCellLine(CellPos at, string where, string text) : ObservableObject
{
    private string _text = text;

    public CellPos At => at;

    public string Where => where;

    public string Text { get => _text; set => Set(ref _text, value); }

    public string RemoveText => Loc.F("Cases_Forget", Where);
}

/// <summary>
/// Cases: a few numbers under a name, to be looked at one after the other and beside each other. Before one is shown the panel says what it would change; nothing gets into the sheet before the
/// button is pressed, and one step back brings back what was there.
/// </summary>
public sealed class CasesPanel : TakesCellsPanel
{
    private const string Cells = "cells";
    private const string Result = "result";

    /// <summary>So many cells are proposed for a new one.</summary>
    private const int MostProposed = 12;

    private Sheet _sheet;
    private string? _chosen;
    private IReadOnlyList<CellPos> _results = [];
    private CasePreview? _preview;
    private bool _overFormulas;
    private string? _problem;
    private long _known = -1;

    // What is being written.
    private string? _instead;
    private string _name = "";
    private string _comment = "";

    public CasesPanel(WorkbookViewModel book)
        : base(book, "Cases_Title")
    {
        _sheet = book.Sheet;
        ShowCommand = new RelayCommand(() => ShellHost.Watch(ShowAsync(false)), () => CanShow);
        NewCommand = new RelayCommand(BeginNew, () => Book.IsWorksheet);
        ChangeCommand = new RelayCommand(BeginChange, () => _chosen is not null);
        DeleteCommand = new RelayCommand(Delete, () => _chosen is not null);
        CompareCommand = new RelayCommand(Compare, () => HasCases);
        ForgetCommand = new RelayCommand(l => Forget((CaseLine)l!));
        SaveCommand = new RelayCommand(Save, () => IsWriting);
        CancelCommand = new RelayCommand(() =>
        {
            IsWriting = false;
            Read();
        });
        RemoveCommand = new RelayCommand(l =>
        {
            Writes = [.. Writes.Where(w => !ReferenceEquals(w, l))];
            Problem = null;
            Raise(nameof(Writes));
        });
        _chosen = Shown;
        Read();
    }

    public ICommand ShowCommand { get; }

    public ICommand NewCommand { get; }

    public ICommand ChangeCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand CompareCommand { get; }

    public ICommand ForgetCommand { get; }

    public ICommand SaveCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand RemoveCommand { get; }

    public override ICommand? DefaultCommand => IsWriting ? SaveCommand : null;

    public override bool StartsAtTop => true;

    public override bool IsEntered => !IsWriting;

    /// <summary>What went wrong, in a sentence.</summary>
    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    // ---- The list ----

    public IReadOnlyList<CaseItem> Items { get; private set; } = [];

    public bool HasCases => Items.Count > 0;

    /// <summary>The list is to be seen, and not the case that is being written.</summary>
    public bool IsList => !IsWriting;

    public bool HasNone => IsList && !HasCases;

    public bool HasChosen => IsList && _preview is not null;

    public string ChosenName => _chosen ?? "";

    /// <summary>The file remembers which one was shown last; it is only chosen here, whatever stands in the cells by now.</summary>
    private string? Shown => _sheet.IsWorksheet && Editor.CasesOf(_sheet) is { Count: > 0 } all ? (int.TryParse((string?)_sheet.Element("scenarios")?.Attribute("show"), out var i) && i >= 0 && i < all.Count ? all[i] : all[0]).Name : null;

    private void Read()
    {
        _known = Editor.Book.History.Position;
        if (!IsWriting && _sheet != Book.Sheet)
        {
            _sheet = Book.Sheet;
            _chosen = Shown;
        }
        var all = Editor.CasesOf(_sheet);
        if (_chosen is null || !all.Any(c => c.Name == _chosen))
        {
            _chosen = Shown;
        }
        if (!all.Select(c => (c.Name, c.Comment.Trim())).SequenceEqual(Items.Select(i => (i.Name, i.Comment))))
        {
            Items = [.. all.Select(c => new CaseItem(c, Choose))];
        }
        foreach (var i in Items)
        {
            i.IsChosen = i.Name == _chosen;
        }
        _results = all.Count == 0 ? [] : _sheet.Cases.Results is { Count: > 0 } own ? own : Book.FindOut(() => Editor.ResultsOf(_sheet, all.SelectMany(c => c.Cells).Select(c => c.At).Distinct())) ?? [];
        Look();
    }

    private void Choose(CaseItem item)
    {
        foreach (var i in Items)
        {
            i.IsChosen = i == item;
        }
        if (_chosen != item.Name)
        {
            (_chosen, _overFormulas) = (item.Name, false);
            Look();
        }
    }

    // ---- What it would change ----

    /// <summary>What the case would put into its cells.</summary>
    public IReadOnlyList<CaseLine> Changes { get; private set; } = [];

    /// <summary>What would come out.</summary>
    public IReadOnlyList<CaseLine> Results { get; private set; } = [];

    public bool HasResults => Results.Count > 0;

    /// <summary>What the user should know before.</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>What becomes of the numbers of now, when nothing is wrong with that.</summary>
    public string? Note { get; private set; }

    /// <summary>Formulas stand where the case has numbers.</summary>
    public bool HasFormulas { get; private set; }

    public bool OverFormulas
    {
        get => _overFormulas;
        set
        {
            if (Set(ref _overFormulas, value))
            {
                Look();
            }
        }
    }

    public bool CanShow => HasChosen && _preview!.Cells.Any(c => !c.IsUnclear && (c.IsFormula ? OverFormulas : !c.IsSame));

    /// <summary>The cells hold the numbers of the case already.</summary>
    public bool IsShown => HasChosen && !_preview!.Cells.Any(c => c.IsUnclear || c.IsFormula || !c.IsSame);

    private void Look()
    {
        var (sheet, name, over) = (_sheet, _chosen, _overFormulas);
        _preview = null;
        Problem = null;
        if (name is not null && !IsWriting)
        {
            try
            {
                var results = _results;
                _preview = Book.FindOut(() => Editor.LookAtCase(sheet, name, results, over));
            }
            catch (EditRefusedException e)
            {
                Problem = WorkbookViewModel.Said(e);
            }
        }
        if (_preview is { } p)
        {
            string Say(CellPos at, CellValue now, CellValue then) => CellWords.Both(sheet, at, now, then) is var (a, b) && now == then ? Loc.F("Cases_Same", a) : Loc.F("Cases_Change", a, b);
            Changes = [.. p.Cells.Select(c => new CaseLine(c.At, Named(c.At), c.IsUnclear ? Loc.Get("Cases_Unclear") : c.IsFormula && !over ? Loc.Get("Cases_FormulaStays") : Say(c.At, c.Now, c.Then), !c.IsSame && !c.IsUnclear && (over || !c.IsFormula)))];
            Results = [.. p.Results.Select(r => new CaseLine(r.At, Named(r.At), Say(r.At, r.Now, r.Then), r.Now != r.Then, p.Results.Count > 1))];
            HasFormulas = p.Cells.Any(c => c.IsFormula && !c.IsUnclear);
            var warnings = new List<string>();
            if (HasFormulas)
            {
                warnings.Add(Loc.Get(over ? "Cases_FormulasGo" : "Cases_Formulas"));
            }
            if (p.Cells.Any(c => c.IsUnclear))
            {
                warnings.Add(Loc.Get("Cases_HasFormula"));
            }
            if (p.Loses)
            {
                warnings.Add(Loc.F("Cases_Loses", SheetCases.Originals[Editor.Syntax.Hungarian ? 0 : 1]));
            }
            Warnings = warnings;
            Note = p is { KeepsOriginal: true, Loses: false } ? Loc.F("Cases_Keeps", SheetCases.Originals[Editor.Syntax.Hungarian ? 0 : 1]) : null;
        }
        else
        {
            (Changes, Results, Warnings, Note, HasFormulas) = ([], [], [], null, false);
        }
        RaiseAll();
    }

    private string Named(CellPos at) => CellWords.Label(_sheet, at) is { Length: > 0 } label ? $"{at} – {label}" : at.ToString();

    // ---- What the buttons do ----

    private async Task ShowAsync(bool accept)
    {
        if (!Book.FinishTyping() || _chosen is not { } name)
        {
            return;
        }
        if (_known != Editor.Book.History.Position)
        {
            // What was typed meanwhile belongs to the numbers of now.
            Read();
        }
        if (_preview is not { } seen || !CanShow)
        {
            return;
        }
        var (sheet, over, position) = (_sheet, _overFormulas, Editor.Book.History.Position);
        try
        {
            if (!Book.Do(() => Editor.ShowCase(sheet, name, over, accept)))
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
                    await ShowAsync(true);
                    Book.Shell.ShowToast(said);
                    return;
                case CheckLevel.Ask:
                    if (await Book.Shell.AskAsync(e.Check.ProblemTitle.Length > 0 ? e.Check.ProblemTitle : Loc.Get("Check_AskTitle"), said, [Loc.Get("Goal_WriteAnyway")]) == 0 && Editor.Book.History.Position == position)
                    {
                        await ShowAsync(true);
                    }
                    return;
                default:
                    Problem = said;
                    return;
            }
        }
        foreach (var at in seen.Cells.Select(c => c.At).Concat(seen.Results.Select(r => r.At)))
        {
            Book.Widen(sheet, at);
        }
        _overFormulas = false;
        Read();
        Book.Shell.ShowToast(Loc.F(seen is { KeepsOriginal: true, Loses: false } ? "Cases_ShownKept" : "Cases_Shown", name, SheetCases.Originals[Editor.Syntax.Hungarian ? 0 : 1]));
    }

    private void Delete()
    {
        var (sheet, name) = (_sheet, _chosen!);
        if (Book.Do(() => Editor.DeleteCase(sheet, name)))
        {
            Read();
            Book.Shell.ShowToast(Loc.F("Cases_Deleted", name));
        }
    }

    private void Forget(CaseLine line)
    {
        var (sheet, left) = (_sheet, _results.Where(r => r != line.At).ToList());
        if (left.Count > 0 && Book.Do(() => Editor.SetCaseResults(sheet, left)))
        {
            Read();
        }
    }

    private void Compare()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        Read();
        var (sheet, results) = (_sheet, _results);
        var labels = Editor.CasesOf(sheet).SelectMany(c => c.Cells).Select(c => c.At).Concat(results).Distinct().ToDictionary(at => at, at => CellWords.Label(sheet, at) is { Length: > 0 } label ? $"{label} ({at})" : at.ToString());
        Sheet? made = null;
        if (Book.Do(() => made = Editor.ReportCases(sheet, results, labels, Loc.Get("Cases_Sheet"))))
        {
            Book.ClosePanel();
            Book.GoTo(made!, Area.Of(0, 0));
            Book.FitNumbers(made!.UsedArea with { Row1 = 3, Col1 = 1 });
            Book.Shell.ShowToast(Loc.F("Cases_Compared", made.Name));
        }
    }

    // ---- Writing one ----

    public bool IsWriting { get; private set; }

    public bool IsNew => IsWriting && _instead is null;

    public string WriteTitle => IsNew ? Loc.Get("Cases_New") : Loc.F("Cases_Changing", _instead ?? "");

    public string Name
    {
        get => _name;
        set
        {
            Set(ref _name, value);
            Problem = null;
        }
    }

    public string Comment { get => _comment; set => Set(ref _comment, value); }

    public IReadOnlyList<CaseCellLine> Writes { get; private set; } = [];

    /// <summary>Another sheet is in front: only cells of its own can be in a case.</summary>
    public string? WrongSheet => IsWriting && _sheet != Book.Sheet ? Loc.F("Cases_OtherSheet", _sheet.Name) : null;

    public bool OffersCells => IsOverSheet || Book.IsWorksheet && _sheet == Book.Sheet && Selection().Any(at => Writes.All(w => w.At != at));

    public string TakeCells => IsOverSheet ? Loc.Get("Cases_PickCells") : Loc.F("Cases_TakeCells", A1.Range(Book.Place.Area));

    public bool OffersResult => IsList && HasCases && (IsOverSheet || Book.IsWorksheet && Editor.FormulaOf(Book.Sheet, Active) is not null && !_results.Contains(Active));

    public string TakeResult => IsOverSheet ? Loc.Get("Cases_PickResult") : Loc.F("Cases_TakeResult", Active);

    private CellPos Active => Editor.Owner(Book.Sheet, Book.Place.Active);

    /// <summary>The selected cells that could be in a case.</summary>
    private IEnumerable<CellPos> Selection() => !Book.IsWorksheet || Book.Place.Areas.Sum(a => (double)a.Rows * a.Cols) > 5000 ? []
        : Book.Place.Areas.SelectMany(a => from r in Enumerable.Range(a.Row1, a.Rows) from c in Enumerable.Range(a.Col1, a.Cols) select Editor.Owner(Book.Sheet, new CellPos(r, c))).Distinct().Where(at => Editor.CanBeInCase(Book.Sheet, at));

    protected override string HintFor(string what) => Loc.Get(what == Cells ? "Cases_PickCellsHint" : "Cases_PickResultHint");

    protected override void Take(string what)
    {
        Problem = null;
        if (_sheet != Book.Sheet)
        {
            Problem = Loc.F("Cases_OtherSheet", _sheet.Name);
            return;
        }
        if (what == Result)
        {
            if (Editor.FormulaOf(_sheet, Active) is null)
            {
                Problem = Loc.F("refused.goalNoFormula", Active);
                return;
            }
            var (sheet, all) = (_sheet, _results.Append(Active).Distinct().ToList());
            if (Book.Do(() => Editor.SetCaseResults(sheet, all)))
            {
                Read();
            }
            return;
        }
        var free = Selection().Where(at => Writes.All(w => w.At != at)).ToList();
        if (free.Count == 0)
        {
            Problem = Loc.Get("Cases_NothingTaken");
        }
        else if (Writes.Count + free.Count > SheetCases.MostCells)
        {
            Problem = Loc.F("refused.caseMany", SheetCases.MostCells);
        }
        else
        {
            Writes = [.. Writes, .. free.Select(at => Line(at, null))];
        }
    }

    private CaseCellLine Line(CellPos at, CellValue? value) => new(at, Named(at), Editor.TypedText(_sheet, at, value ?? _sheet.ValueAt(at.Row, at.Col)));

    private void BeginNew()
    {
        if (!Book.FinishTyping() || !Book.IsWorksheet)
        {
            return;
        }
        _sheet = Book.Sheet;
        var all = Editor.CasesOf(_sheet);
        var number = all.Count + 1;
        while (_sheet.Cases.Named(Loc.F("Cases_NewName", number)) is not null)
        {
            number++;
        }
        (_instead, _name, _comment) = (null, Loc.F("Cases_NewName", number), "");
        // The same cells as in the others can be compared; else the numbers that are selected, or those the selected result is made of.
        IEnumerable<CellPos> cells = all.SelectMany(c => c.Cells).Select(c => Editor.Owner(_sheet, c.At)).Distinct().Take(SheetCases.MostCells);
        if (all.Count == 0)
        {
            var selected = Selection().Where(at => _sheet.ValueAt(at.Row, at.Col).IsNumber).Take(MostProposed + 1).ToList();
            cells = selected.Count is > 0 and <= MostProposed ? selected
                : Editor.FormulaOf(_sheet, Active) is not null ? Editor.InputsOf(_sheet, Active.Row, Active.Col, 60).Where(i => i.Sheet == _sheet).Select(i => new CellPos(i.Row, i.Col)).Where(at => Editor.CanBeInCase(_sheet, at)).Take(MostProposed) : [];
        }
        Writes = [.. cells.Distinct().Where(at => Editor.CanBeInCase(_sheet, at)).Select(at => Line(at, null))];
        (IsWriting, Problem) = (true, null);
        RaiseAll();
    }

    private void BeginChange()
    {
        if (_sheet.Cases.Named(_chosen!) is not { } c)
        {
            return;
        }
        (_instead, _name, _comment) = (c.Name, c.Name, c.Comment);
        Writes = [.. c.Cells.Select(x => Line(Editor.Owner(_sheet, x.At), x.IsFormula ? (CellValue?)null : _sheet.Cases.ValueOf(x)))];
        (IsWriting, Problem) = (true, null);
        RaiseAll();
    }

    private void Save()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        var (sheet, name, comment, instead) = (_sheet, _name.Trim(), _comment.Trim(), _instead);
        if (name.Length == 0)
        {
            Problem = Loc.Get("refused.caseName");
            return;
        }
        if (instead is null && sheet.Cases.Named(name) is { } taken)
        {
            Problem = Loc.F("refused.caseTwice", taken.Name);
            return;
        }
        if (Writes.Count == 0)
        {
            Problem = Loc.Get("refused.caseEmpty");
            return;
        }
        var cells = new List<(CellPos At, CellValue? Value)>();
        foreach (var w in Writes)
        {
            if (w.Text.TrimStart().StartsWith('='))
            {
                Problem = Loc.F("refused.caseText", w.At);
                return;
            }
            cells.Add((w.At, Editor.ReadTyped(sheet, w.At, w.Text)));
        }
        if (Book.Do(() => Editor.SaveCase(sheet, name, cells, comment, instead)))
        {
            (IsWriting, _chosen) = (false, name);
            Read();
            Book.Shell.ShowToast(Loc.F("Cases_Saved", name));
        }
    }

    // ---- The sheet changes under the panel ----

    public override void ContentChanged()
    {
        if (_known == Editor.Book.History.Position)
        {
            return;
        }
        if (IsWriting && Editor.Book.Sheets.Contains(_sheet) && (_instead is null || _sheet.Cases.Named(_instead) is not null))
        {
            // What has been typed here stays; a cell may have got a formula meanwhile, and then saving says so.
            _known = Editor.Book.History.Position;
            RaiseAll();
            return;
        }
        IsWriting = false;
        Read();
    }

    public override void SheetChanged()
    {
        if (IsWriting)
        {
            RaiseAll();
            return;
        }
        Read();
    }

    public override void LanguageChanged() => Read();
}
