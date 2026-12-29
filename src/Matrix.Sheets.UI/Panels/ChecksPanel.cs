// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>Says in words what may be typed into a cell.</summary>
public static class CheckText
{
    private const int MostItems = 8;

    /// <summary>The kinds offered, the most useful ones first.</summary>
    public static IReadOnlyList<CheckKind> Offered { get; } = [CheckKind.List, CheckKind.Whole, CheckKind.Number, CheckKind.Date, CheckKind.Time, CheckKind.Length, CheckKind.Formula, CheckKind.Any];

    /// <summary>How a number, date or time can be limited; null for not at all.</summary>
    public static IReadOnlyList<Comparison?> Limits { get; } = [null, Comparison.Between, Comparison.AtLeast, Comparison.AtMost, Comparison.Greater, Comparison.Less, Comparison.Equal, Comparison.NotEqual, Comparison.NotBetween];

    /// <summary>Days are early or late, not small or large.</summary>
    private static string KeyOf(CheckKind kind, Comparison? comparison) => (kind is CheckKind.Date or CheckKind.Time ? "CheckDay_" : "CheckLimit_") + (comparison is { } c ? c.ToString() : "None");

    /// <summary>A limit with dots where the values go.</summary>
    public static string Pattern(CheckKind kind, Comparison? comparison) => Loc.F(KeyOf(kind, comparison), "…", "…");

    private static string Items(IReadOnlyList<string> items) => string.Join(", ", items.Take(MostItems)) + (items.Count > MostItems ? "…" : "");

    /// <summary>A check in the list of checks.</summary>
    public static string Of(Editor editor, CellCheck check)
    {
        if (!check.IsKnown)
        {
            return Loc.Get("Check_Unknown");
        }
        switch (check.Kind)
        {
            case CheckKind.Any:
                return Loc.Get("CheckKind_Any");
            case CheckKind.List when check.Items is { } items:
                return Loc.F("Check_ListOf", Items(items));
            case CheckKind.List:
                return Loc.F("Check_ListFrom", check.Tree(0) is AreaNode ? editor.CheckValue(check, 0)[1..].Replace("$", "") : editor.CheckValue(check, 0));
            case CheckKind.Formula:
                return Loc.F("When_Formula", editor.CheckValue(check, 0));
        }
        var kind = Loc.Get("CheckKind_" + check.Kind);
        return check.HasNoLimit ? kind : $"{kind}: {Loc.F(KeyOf(check.Kind, check.Comparison), editor.CheckValue(check, 0), check.Comparison is Comparison.Between or Comparison.NotBetween ? editor.CheckValue(check, 1) : "")}";
    }

    /// <summary>A check as it was asked for, before it is on any cell.</summary>
    public static string Of(CheckDraft check) => check.Kind switch
    {
        CheckKind.Any => Loc.Get("CheckKind_Any"),
        CheckKind.List when check.First.Trim().Length == 0 => Loc.F("Check_ListOf", Items(check.Items)),
        CheckKind.List => Loc.F("Check_ListFrom", check.First.Trim().TrimStart('=')),
        CheckKind.Formula => Loc.F("When_Formula", check.First),
        _ when check.Comparison is null => Loc.Get("CheckKind_" + check.Kind),
        _ => $"{Loc.Get("CheckKind_" + check.Kind)}: {Loc.F(KeyOf(check.Kind, check.Comparison), check.First, check.Second)}",
    };

    /// <summary>What a cell needs, said to someone who has typed something else.</summary>
    public static string Needs(Editor editor, Sheet sheet, CellCheck check, CellPos at)
    {
        switch (check.Kind)
        {
            case CheckKind.List when check.HasArrow:
                return Loc.Get("Check_NeedsList");
            case CheckKind.List:
                return Loc.F("Check_NeedsOneOf", Items([.. (sheet.Checks.ChoicesAt(at.Row, at.Col)?.Shown ?? []).Take(MostItems + 1).Select(c => c.Text)]));
            case CheckKind.Formula:
                return Loc.F("Check_NeedsFormula", editor.CheckValue(check, 0));
        }
        var limit = check.HasNoLimit ? "" : ": " + Loc.F(KeyOf(check.Kind, check.Comparison), editor.CheckLimitAt(sheet, check, 0, at), check.Comparison is Comparison.Between or Comparison.NotBetween ? editor.CheckLimitAt(sheet, check, 1, at) : "");
        // A Hungarian date ends with a full stop already.
        return Loc.F("CheckNeeds_" + check.Kind, limit.EndsWith('.') ? limit[..^1] : limit);
    }

    /// <summary>What to say about something that does not suit: the words of the file's maker, or else what the cell needs.</summary>
    /// <param name="editor">The editor of the workbook.</param>
    /// <param name="sheet">The sheet.</param>
    /// <param name="check">The check.</param>
    /// <param name="at">The cell.</param>
    /// <param name="titled">The title stands somewhere else.</param>
    public static string Problem(Editor editor, Sheet sheet, CellCheck check, CellPos at, bool titled = false)
    {
        var text = check.Problem.Length > 0 ? check.Problem : Needs(editor, sheet, check, at);
        return titled || check.ProblemTitle.Length == 0 ? text : $"{check.ProblemTitle.TrimEnd('.', ':')}: {text}";
    }
}

/// <summary>A check in the list.</summary>
public sealed record CheckItem(CellCheck Check, string Text, string Where, bool CanChange, bool IsSlow = false);

/// <summary>What may be typed where on the sheet ("data validation"), and what is wrong already.</summary>
public sealed class ChecksPanel : PanelViewModel
{
    public override bool IsEntered => true;

    private const int Most = 200;
    private const int MostMarked = 1000;
    private SheetChecks? _read;
    private int _times;
    private bool _marks;
    private List<CellPos> _wrong = [];

    public ChecksPanel(WorkbookViewModel book)
        : base(book, "Check_Title")
    {
        NewCommand = new RelayCommand(() => book.Open(new CheckPanel(book, null)));
        GoCommand = new RelayCommand(c => RulesPanel.Select(book, ((CheckItem)c!).Check.Areas));
        ChangeCommand = new RelayCommand(c => Change(((CheckItem)c!).Check));
        DeleteCommand = new RelayCommand(c => book.Do(() => Editor.RemoveCheck(book.Sheet, ((CheckItem)c!).Check)));
        NextCommand = new RelayCommand(Next, () => _wrong.Count > 0);
        Read();
    }

    public ICommand NewCommand { get; }

    public ICommand GoCommand { get; }

    public ICommand ChangeCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand NextCommand { get; }

    public IReadOnlyList<CheckItem> Items { get; private set; } = [];

    public bool IsEmpty => Items.Count == 0;

    /// <summary>Said when not every check is in the list.</summary>
    public string? More { get; private set; }

    private void Read()
    {
        var checks = Book.IsWorksheet ? Book.Sheet.Checks : null;
        (_read, _times) = (checks, Book.Book.RuleTimes.Version);
        var all = checks?.All ?? [];
        Items = [.. all.Take(Most).Select(c => new CheckItem(c, CheckText.Of(Editor, c), RuleText.Where(c.Areas), c.IsKnown, checks!.IsSlow(c)))];
        More = all.Count > Most ? Loc.F("Rules_More", all.Count, Most) : null;
        Raise(nameof(Items));
        Raise(nameof(More));
        Raise(nameof(IsEmpty));
    }

    private void Change(CellCheck check)
    {
        RulesPanel.Select(Book, check.Areas);
        Book.Open(new CheckPanel(Book, check));
    }

    // ---- Cells that hold something else ----

    /// <summary>The cells holding something their checks would not let in are framed.</summary>
    public bool Marks
    {
        get => _marks;
        set
        {
            if (Set(ref _marks, value))
            {
                Look();
            }
        }
    }

    public bool HasWrong => _marks && _wrong.Count > 0;

    /// <summary>How many there are, and what is wrong with the one the user is at.</summary>
    public string Result
    {
        get
        {
            if (!_marks)
            {
                return "";
            }
            var count = _wrong.Count == 0 ? Loc.Get("Check_NoneWrong") : Loc.F(_wrong.Count >= MostMarked ? "Check_ManyWrong" : "Check_SomeWrong", _wrong.Count);
            var at = Book.Place.Active;
            return Book.IsWorksheet && _wrong.Contains(at) && Book.Sheet.Checks.At(at.Row, at.Col) is { } check ? $"{count}\n{at}: {CheckText.Problem(Editor, Book.Sheet, check, at)}" : count;
        }
    }

    public IEnumerable<(int Row, int Col)> MarkedOn(Sheet sheet) => _marks && sheet == Book.Sheet ? _wrong.Select(w => (w.Row, w.Col)) : [];

    private void Look()
    {
        _wrong = _marks && Book.IsWorksheet ? Book.Sheet.Checks.Wrong(MostMarked) : [];
        Raise(nameof(Result));
        Raise(nameof(HasWrong));
        Book.SheetView.Grid.RedrawOverlay();
    }

    private void Next()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        var at = Book.Place.Active;
        var next = _wrong[Math.Max(0, _wrong.FindIndex(w => w.Row > at.Row || w.Row == at.Row && w.Col > at.Col))];
        Book.Place.Go(next.Row, next.Col);
        Book.SheetView.Grid.BringIntoView(next.Row, next.Col);
    }

    // ---- The sheet changes under the panel ----

    /// <summary>Moving about in the sheet does not change the list.</summary>
    public override void PlaceChanged()
    {
        if (_read != (Book.IsWorksheet ? Book.Sheet.Checks : null) || _times != Book.Book.RuleTimes.Version)
        {
            Read();
            Look();
        }
        Raise(nameof(Result));
    }

    public override void ContentChanged()
    {
        PlaceChanged();
        if (_marks)
        {
            Look();
        }
    }

    public override void LanguageChanged()
    {
        Read();
        base.LanguageChanged();
    }
}

/// <summary>What may be typed into the selected cells, in three steps: where, what, and what happens otherwise.</summary>
public sealed class CheckPanel : CellsFormPanel
{
    private readonly CellCheck? _check;
    private readonly CheckDraft _before;
    private CheckKind _kind = CheckKind.List;
    private bool _fromCells;
    private string _items = "";
    private string _source = "";
    private Comparison? _comparison;
    private string _first = "";
    private string _second = "";
    private string _formula = "";
    private string _level = nameof(CheckLevel.Stop);
    private string _prompt = "";
    private string _words = "";
    private bool _arrow = true;
    private bool _more;
    private string? _problem;
    private (Sheet Sheet, IReadOnlyList<Area> Areas, string Source)? _target;

    /// <param name="book">The workbook.</param>
    /// <param name="check">The check to change; null for a new one.</param>
    public CheckPanel(WorkbookViewModel book, CellCheck? check)
        : base(book, check is null ? "Check_NewTitle" : "Check_ChangeTitle", check is null ? null : book.Sheet)
    {
        _check = check;
        _before = (check is null ? null : Editor.Draft(book.Sheet, check)) ?? new CheckDraft(CheckKind.List);
        ApplyCommand = new RelayCommand(Apply);
        CancelCommand = new RelayCommand(Cancel);
        MoreCommand = new RelayCommand(() => HasMore = !HasMore);
        if (check is not null)
        {
            Take(_before);
        }
    }

    public ICommand ApplyCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand MoreCommand { get; }

    public override ICommand? DefaultCommand => ApplyCommand;

    private void Take(CheckDraft d)
    {
        _kind = d.Kind;
        if (d.Kind == CheckKind.List)
        {
            (_fromCells, _source, _items) = (d.First.Length > 0, d.First, string.Join(Environment.NewLine, d.Items));
        }
        else if (d.Kind == CheckKind.Formula)
        {
            _formula = d.First;
        }
        else
        {
            (_comparison, _first, _second) = (d.Comparison, d.First, d.Second);
        }
        _level = d.IsEnforced ? d.Level.ToString() : "None";
        (_prompt, _words, _arrow) = (d.Prompt, d.Problem, d.HasArrow);
        _more = _prompt.Length > 0 || _words.Length > 0 || !_arrow;
    }

    private void Field(ref string field, string value, string name)
    {
        if (field != value)
        {
            field = value;
            Raise(name);
            Problem = null;
        }
    }

    // ---- 1. Where ----

    /// <summary>The check is for what is selected in the sheet, or was when the cells of the list began to be picked.</summary>
    protected override (Sheet Sheet, IReadOnlyList<Area> Areas) Target => _target is { } t ? (t.Sheet, t.Areas) : base.Target;

    public override bool IsSingle => !IsTaking && base.IsSingle;

    // ---- 2. What ----

    public IReadOnlyList<Option<CheckKind>> Kinds => [.. CheckText.Offered.Select(k => new Option<CheckKind>(k, Loc.Get(k == CheckKind.List ? "Check_OnlyList" : k == CheckKind.Formula ? "Check_ByFormula" : "CheckKind_" + k)))];

    public Option<CheckKind>? Kind
    {
        get => Kinds.First(k => k.Value == _kind);
        set
        {
            if (value is not null && value.Value != _kind)
            {
                EndPicking(true);
                _kind = value.Value;
                Problem = null;
                RaiseAll();
            }
        }
    }

    public bool IsList => _kind == CheckKind.List;

    public bool IsTyped => IsList && !_fromCells;

    public bool IsFromCells => IsList && _fromCells;

    public IReadOnlyList<Option<bool>> Sources => [new(false, Loc.Get("Check_TypedItems")), new(true, Loc.Get("Check_FromCells"))];

    public Option<bool>? Source
    {
        get => Sources.First(s => s.Value == _fromCells);
        set
        {
            if (value is not null && value.Value != _fromCells)
            {
                EndPicking(true);
                _fromCells = value.Value;
                Problem = null;
                RaiseAll();
            }
        }
    }

    /// <summary>The choices, one in each line.</summary>
    public string ItemsText
    {
        get => _items;
        set => Field(ref _items, value, nameof(ItemsText));
    }

    /// <summary>The cells the choices are in.</summary>
    public string SourceText
    {
        get => _source;
        set => Field(ref _source, value, nameof(SourceText));
    }

    /// <summary>The user is selecting the cells the choices are in; the check stays for the cells selected before.</summary>
    public bool IsTaking => _target is not null;

    public override bool IsPicking => IsTaking || base.IsPicking;

    public override string PickHint => IsTaking ? Loc.Get("Check_Picking") : base.PickHint;

    public override string Picked => IsTaking ? SourceText : base.Picked;

    protected override void Pick()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        if (IsPicking)
        {
            EndPicking(true);
            return;
        }
        if (!Home.IsWorksheet)
        {
            return;
        }
        Book.Show(Home);
        Book.ChoosePicture(null);
        _target = (Home, [.. Book.Place.Areas], _source);
        Problem = null;
        RaiseAll();
        Book.SheetView.Arrange();
        Book.SheetView.FocusSheet();
    }

    /// <summary>Back to the cells the check is for.</summary>
    public override void EndPicking(bool keep)
    {
        base.EndPicking(keep);
        if (_target is not { } t)
        {
            return;
        }
        // From here on the selection is not the source of the list any more.
        _target = null;
        if (!keep)
        {
            _source = t.Source;
        }
        if (Book.Book.Sheets.Contains(t.Sheet))
        {
            Book.Show(t.Sheet);
            RulesPanel.Select(Book, t.Areas);
        }
        RaiseAll();
        Book.SheetView.Arrange();
    }

    public bool HasLimit => _kind is CheckKind.Whole or CheckKind.Number or CheckKind.Date or CheckKind.Time or CheckKind.Length;

    public bool HasFirst => HasLimit && _comparison is not null;

    public bool HasSecond => HasLimit && _comparison is Comparison.Between or Comparison.NotBetween;

    public IReadOnlyList<Option<string>> Limits => [.. CheckText.Limits.Select(l => new Option<string>(l?.ToString() ?? "", CheckText.Pattern(_kind, l)))];

    public Option<string>? Limit
    {
        get => Limits.First(l => l.Value == (_comparison?.ToString() ?? ""));
        set
        {
            if (value is not null && value.Value != (_comparison?.ToString() ?? ""))
            {
                _comparison = value.Value.Length == 0 ? null : Enum.Parse<Comparison>(value.Value);
                Problem = null;
                RaiseAll();
            }
        }
    }

    public string First
    {
        get => _first;
        set => Field(ref _first, value, nameof(First));
    }

    public string Second
    {
        get => _second;
        set => Field(ref _second, value, nameof(Second));
    }

    public string LimitHint => Loc.Get(_kind switch { CheckKind.Date => "Check_DateHint", CheckKind.Time => "Check_TimeHint", CheckKind.Length => "Check_LengthHint", _ => "Rules_ValueHint" });

    public bool HasFormula => _kind == CheckKind.Formula;

    public string Formula
    {
        get => _formula;
        set => Field(ref _formula, value, nameof(Formula));
    }

    // ---- 3. Otherwise ----

    public bool HasLevel => _kind != CheckKind.Any;

    public IReadOnlyList<Option<string>> Levels => [.. ((string[])["Stop", "Ask", "Tell", "None"]).Select(l => new Option<string>(l, Loc.Get("CheckLevel_" + l)))];

    public Option<string>? Level
    {
        get => Levels.First(l => l.Value == _level);
        set
        {
            if (value is not null && Set(ref _level, value.Value))
            {
                Raise(nameof(HasWords));
            }
        }
    }

    // ---- What few people need ----

    public bool HasMore
    {
        get => _more || _kind == CheckKind.Any;
        set
        {
            _more = value;
            Raise();
            Raise(nameof(MoreText));
            Raise(nameof(HasWords));
        }
    }

    public bool CanMore => _kind != CheckKind.Any;

    public string MoreText => Loc.Get(_more ? "Check_Less" : "Check_More");

    public string Prompt
    {
        get => _prompt;
        set => Field(ref _prompt, value, nameof(Prompt));
    }

    public bool HasWords => HasMore && HasLevel && _level != "None";

    /// <summary>What to say when something else is typed.</summary>
    public string Words
    {
        get => _words;
        set => Field(ref _words, value, nameof(Words));
    }

    public bool HasArrow
    {
        get => _arrow;
        set => Set(ref _arrow, value);
    }

    // ---- Done ----

    public string? Problem
    {
        get => _problem;
        private set => Set(ref _problem, value);
    }

    /// <summary>The choices as typed: one in a line, or all in one line with commas or semicolons between them.</summary>
    private List<string> ReadItems()
    {
        var lines = _items.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return lines is not [var only] ? lines : [.. only.Split(only.Contains(';') ? ';' : ',').Select(i => i.Trim()).Where(i => i.Length > 0)];
    }

    private CheckDraft Draft() => _before with
    {
        Kind = _kind, Comparison = HasLimit ? _comparison : null, Items = IsTyped ? ReadItems() : [],
        First = _kind switch { CheckKind.List => _fromCells ? _source.Trim() : "", CheckKind.Formula => _formula, _ => HasFirst ? _first : "" }, Second = HasSecond ? _second : "",
        Level = Enum.TryParse<CheckLevel>(_level, out var level) ? level : _before.Level, IsEnforced = _level != "None", HasArrow = _arrow,
        Prompt = _prompt, PromptTitle = _prompt.Trim().Length > 0 ? _before.PromptTitle : "", Problem = _words, ProblemTitle = _words.Trim().Length > 0 || _before.Problem.Length == 0 ? _before.ProblemTitle : "",
    };

    private void Apply()
    {
        var (sheet, areas) = Target;
        if (!sheet.IsWorksheet)
        {
            return;
        }
        var draft = Draft();
        if (draft is { Kind: CheckKind.List, First: "" } && _fromCells)
        {
            Problem = Loc.Get("Check_NoSource");
            return;
        }
        if (draft.Kind == CheckKind.Any && draft.Prompt.Trim().Length == 0)
        {
            Problem = Loc.Get("Check_NoPrompt");
            return;
        }
        string? problem = null;
        var done = Book.Do(() =>
        {
            // A closing bracket forgotten at the end is put there, as when typing into a cell.
            FormulaException? wrong = null;
            foreach (var end in (string[])["", ")", "))", ")))"])
            {
                try
                {
                    Editor.SetCheck(sheet, _check, areas, draft with { First = draft.First + (draft.First.Trim().Length > 0 && (_kind is CheckKind.List or CheckKind.Formula || Editor.IsFormula(draft.First)) ? end : ""), Second = draft.Second + (Editor.IsFormula(draft.Second) ? end : "") });
                    return;
                }
                catch (FormulaException e)
                {
                    wrong ??= e;
                }
                catch (EditRefusedException e)
                {
                    problem = Loc.F(e.Key, e.Args);
                    return;
                }
            }
            problem = Book.Explain(wrong!);
        });
        if (problem is not null)
        {
            Problem = problem;
        }
        else if (done)
        {
            EndPicking(true);
            Book.Show(sheet);
            Book.Open(new ChecksPanel(Book));
        }
    }

    private void Cancel()
    {
        EndPicking(true);
        Book.Open(new ChecksPanel(Book));
    }

    // ---- The sheet changes under the panel ----

    public override void PlaceChanged()
    {
        if (_target is { } t && Book.IsWorksheet && !(Book.Sheet == t.Sheet && Book.Place.Areas.SequenceEqual(t.Areas)))
        {
            SourceText = (Book.Sheet == t.Sheet ? "" : Printer.SheetPrefix(new SheetSpec(Book.Sheet.Name))) + A1.Range(Book.Place.Area);
        }
        base.PlaceChanged();
    }

    /// <summary>The check or its sheet may be gone, for example by undoing.</summary>
    public override void ContentChanged()
    {
        var sheet = Target.Sheet;
        if (!Book.Book.Sheets.Contains(sheet) || _check is not null && !(sheet.IsWorksheet && sheet.Checks.All.Any(_check.IsSame)))
        {
            _target = null;
            Book.Open(new ChecksPanel(Book));
        }
    }
}
