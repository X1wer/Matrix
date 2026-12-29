// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>Says in words how a result is put together: "the last word of “Name” + “, ” + the first word of “Name”".</summary>
internal static class ExampleWords
{
    public static string Of(ExamplePlan plan) => string.Join(" + ", plan.Pieces.Select(p => p switch
    {
        SamePiece s => Loc.F("Flash_Same", s.Text.Trim().Length == 0 ? Loc.Get("Flash_Space") : s.Text),
        TakenPiece t => Of(t, plan.Names.GetValueOrDefault(t.Column) ?? A1.Col(t.Column)),
        _ => "",
    }));

    private static string Nth(int n) => n switch { 1 => Loc.Get("Flash_First"), -1 => Loc.Get("Flash_Last"), < 0 => Loc.F("Flash_FromEnd", -n), _ => Loc.F("Flash_Nth", n) };

    private static string Of(TakenPiece t, string name)
    {
        name = name.Length > 40 ? name[..40] + "…" : name;
        var what = t switch
        {
            { View: not CellView.Text } => Loc.F("Flash_View_" + t.View switch { CellView.MonthTwo => CellView.Month, CellView.MonthShort => CellView.MonthName, CellView.DayTwo => CellView.Day, CellView.WeekdayShort => CellView.Weekday, var v => v }, name),
            { From.Kind: CutKind.Edge, To.Kind: CutKind.Edge } => Loc.F("Flash_Cell", name),
            { From.Kind: CutKind.Word or CutKind.Letters, To: { Kind: CutKind.Count, Number: 1 } } => Loc.F("Flash_Initial", name, Nth(t.From.Number)),
            { From.Kind: CutKind.Edge, To: { Kind: CutKind.Count, Number: 1 } } => Loc.F("Flash_Initial", name, Nth(1)),
            { From.Kind: CutKind.Word or CutKind.Letters } when t.From == t.To => Loc.F("Flash_Word", name, Nth(t.From.Number)),
            { From.Kind: CutKind.Digits or CutKind.Amount } when t.From == t.To => Loc.F("Flash_Number", name, Nth(t.From.Number)),
            { From.Kind: CutKind.Edge, To: { Kind: CutKind.Sign, Sign: not ' ' } } => Loc.F("Flash_Before", name, t.To.Sign),
            { To.Kind: CutKind.Edge, From: { Kind: CutKind.Sign, Sign: not ' ' } } => Loc.F("Flash_After", name, t.From.Sign),
            { From: { Kind: CutKind.Sign, Sign: not ' ' }, To: { Kind: CutKind.Sign, Sign: not ' ' } } => Loc.F("Flash_Between", name, t.From.Sign, t.To.Sign),
            _ => Loc.F("Flash_Part", name),
        };
        return t.Case == LetterCase.AsIs ? what : what + Loc.Get("Flash_Case_" + t.Case);
    }
}

/// <summary>A row that is going to be filled.</summary>
public sealed record FlashSample(string Beside, string Result)
{
    public override string ToString() => $"{Beside}: {Result}";
}

/// <summary>Filling a column after one or two examples: how it is done, what the rule is, and what the first rows would get.</summary>
public sealed class FlashPanel : PanelViewModel
{
    /// <summary>In a longer list the rule is only looked for when the button is pressed.</summary>
    private const int MostRows = 20_000;

    private string? _problem;
    private string? _rule;
    private string? _done;
    private int _count;

    public FlashPanel(WorkbookViewModel book)
        : base(book, "Flash_Title")
    {
        FillCommand = new RelayCommand(Fill, () => Book.IsWorksheet);
        Look();
    }

    public ICommand FillCommand { get; }

    public override ICommand? DefaultCommand => FillCommand;

    public override bool StartsAtTop => true;

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    /// <summary>How the results are made, in words.</summary>
    public string? Rule { get => _rule; private set => Set(ref _rule, value); }

    /// <summary>What has been done.</summary>
    public string? Done { get => _done; private set => Set(ref _done, value); }

    public ObservableCollection<FlashSample> Samples { get; } = [];

    public bool HasSamples => Samples.Count > 0;

    public string FillText => _count > 0 ? Loc.F("Flash_Fill", _count) : Loc.Get("Flash_FillAny");

    private void Look()
    {
        (Problem, Rule, _count) = (null, null, 0);
        Samples.Clear();
        if (Book.IsWorksheet)
        {
            var at = Book.Place.Active;
            try
            {
                if (Editor.ListAt(Book.Sheet, Area.Of(at.Row, at.Col)).Area.Rows <= MostRows)
                {
                    Show(Editor.PlanExamples(Book.Sheet, at, Book.FlashedIn(Book.Sheet, at.Col)));
                }
            }
            catch (EditRefusedException e)
            {
                Problem = Loc.F(e.Key, e.Args);
            }
        }
        RaiseAll();
    }

    private void Show(ExamplePlan plan)
    {
        (Rule, _count) = (ExampleWords.Of(plan), plan.Rows.Count);
        var beside = plan.Pieces.OfType<TakenPiece>().Select(p => p.Column).DefaultIfEmpty(plan.Column).First();
        foreach (var (row, text) in plan.Rows.Take(5))
        {
            Samples.Add(new FlashSample(Editor.Shown(plan.Sheet, row, beside), text));
        }
    }

    private void Fill()
    {
        if (Book.FillByExample() is { } plan)
        {
            Look();
            // Everything is full now, which is no problem but the result.
            Problem = null;
            Done = (plan.Missing > 0 ? Loc.F("Flash_DoneSome", plan.Rows.Count, plan.Missing) : Loc.F("Flash_Done", plan.Rows.Count)) + " " + Loc.Get("Flash_Correct");
            Rule = ExampleWords.Of(plan);
        }
        else
        {
            Done = null;
        }
        RaiseAll();
    }

    private CellPos? _at;

    public override void PlaceChanged()
    {
        if (_at != Book.Place.Active)
        {
            _at = Book.Place.Active;
            Look();
        }
    }

    public override void ContentChanged()
    {
        var done = Done;
        Look();
        if (Book.FlashedIn(Book.Sheet, Book.Place.Active.Col) is not null && done is not null)
        {
            Done = done;
            Problem = null;
        }
        else
        {
            Done = null;
        }
        RaiseAll();
    }

    public override void LanguageChanged() => Look();
}

/// <summary>A list of words of the user's own.</summary>
public sealed record OwnList(string Words)
{
    public int Count => Words.Split('\n').Length;

    public override string ToString() => string.Join(", ", Words.Split('\n').Take(6)) + (Count > 6 ? "…" : "");
}

/// <summary>Lists of words that follow each other: written into one cell and dragged, the first is followed by the others.</summary>
public sealed class OwnListsPanel : PanelViewModel
{
    private const int MostLists = 100;

    private OwnList? _selected;
    private string _text = "";
    private string? _problem;

    public OwnListsPanel(WorkbookViewModel book)
        : base(book, "Lists_Title")
    {
        SaveCommand = new RelayCommand(Save);
        NewCommand = new RelayCommand(() => Choose(null));
        DeleteCommand = new RelayCommand(Delete, () => _selected is not null);
        TakeCommand = new RelayCommand(Take, () => Book.IsWorksheet);
        Read();
        Choose(Lists.FirstOrDefault());
        if (Lists.Count == 0 && !Book.Place.Areas[0].IsSingle)
        {
            // Whoever comes here with words selected wants them to be the list.
            Take();
        }
    }

    public ICommand SaveCommand { get; }

    public ICommand NewCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand TakeCommand { get; }

    public ObservableCollection<OwnList> Lists { get; } = [];

    public bool HasLists => Lists.Count > 0;

    public OwnList? Selected
    {
        get => _selected;
        set
        {
            if (value is not null && value != _selected)
            {
                Choose(value);
            }
        }
    }

    /// <summary>One word in a line.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value))
            {
                Problem = null;
            }
        }
    }

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    public string SaveText => Loc.Get(_selected is null ? "Lists_Add" : "Lists_Save");

    private void Read()
    {
        Lists.Clear();
        foreach (var l in Book.SheetsModule.Settings.FillLists)
        {
            Lists.Add(new OwnList(l));
        }
    }

    private void Choose(OwnList? list)
    {
        (_selected, _text) = (list, list?.Words ?? "");
        Problem = null;
        RaiseAll();
    }

    private static List<string> WordsOf(string text) => [.. text.ReplaceLineEndings("\n").Split('\n').Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    private void Save()
    {
        // Whoever writes them beside each other means the same.
        var words = WordsOf(_text) is [var one] && one.IndexOfAny([',', ';']) > 0 ? WordsOf(one.Replace(',', '\n').Replace(';', '\n')) : WordsOf(_text);
        if (words.Count < 2 || words.Count > SortStep.MostWords || words.Exists(w => w.Length > 255))
        {
            Problem = Loc.F("Lists_Few", SortStep.MostWords);
            return;
        }
        if (words.TrueForAll(w => double.TryParse(w, out _)))
        {
            Problem = Loc.Get("Lists_Numbers");
            return;
        }
        var text = string.Join('\n', words);
        var before = _selected?.Words;
        if (before is null && Lists.Count >= MostLists)
        {
            Problem = Loc.F("Lists_Many", MostLists);
            return;
        }
        Change(lists =>
        {
            var at = before is null ? -1 : lists.IndexOf(before);
            lists.Remove(text);
            if (at >= 0 && before != text)
            {
                lists.Remove(before!);
            }
            lists.Insert(at >= 0 ? Math.Min(at, lists.Count) : lists.Count, text);
        });
        Choose(Lists.First(l => l.Words == text));
        Book.Shell.ShowToast(Loc.F("Lists_Saved", words[0], words[1]));
    }

    private void Delete()
    {
        if (_selected is { } list)
        {
            Change(lists => lists.Remove(list.Words));
            Choose(Lists.FirstOrDefault());
        }
    }

    private void Change(Action<List<string>> change)
    {
        Book.SheetsModule.ChangeSettings(s => change(s.FillLists));
        // Other windows have them as well.
        foreach (var w in Book.Shell.Host.Windows)
        {
            (w.ViewModel.Document as WorkbookViewModel)?.TakeOwnLists();
        }
        Read();
    }

    /// <summary>The words of the selected cells, in their order.</summary>
    private void Take()
    {
        var words = Book.Place.Areas.SelectMany(a => Book.Sheet.Cells.In(a)).Take(5000).Select(x => Editor.Shown(Book.Sheet, x.Row, x.Col).ReplaceLineEndings(" ").Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(SortStep.MostWords).ToList();
        if (words.Count < 2)
        {
            Problem = Loc.Get("Lists_NoCells");
            return;
        }
        _selected = null;
        Text = string.Join('\n', words);
        RaiseAll();
    }
}

/// <summary>Goes through the words of the sheet that Windows takes for wrong, one after the other, as a teacher would.</summary>
public sealed class SpellingPanel : PanelViewModel
{
    internal static readonly string[] Offered = ["hu-HU", "en-US", "en-GB", "de-DE"];

    private Option<string> _language;
    private SpellWalk? _walk;
    private string _with = "";
    private string? _result;
    private int _changed;
    private bool _busy;

    public SpellingPanel(WorkbookViewModel book)
        : base(book, "Spell_Title")
    {
        _language = Languages.FirstOrDefault(l => l.Value == book.SpellLanguage) ?? Languages[0];
        FixCommand = new RelayCommand(w => Fix(w as string ?? _with, false), _ => HasWord);
        FixAllCommand = new RelayCommand(() => Fix(_with, true), () => HasWord);
        SkipCommand = new RelayCommand(() => Go(w => w.Skip()), () => HasWord);
        SkipAllCommand = new RelayCommand(() => Go(w => w.SkipAll()), () => HasWord);
        KeepCommand = new RelayCommand(Keep, () => HasWord);
        AgainCommand = new RelayCommand(() =>
        {
            if (_isStopped)
            {
                Go(_ => { });
            }
            else
            {
                Begin();
            }
        }, () => Book.IsWorksheet);
        SettingsCommand = new RelayCommand(() => Book.Shell.Host.Opener.OpenLanguageSettings());
        Begin();
    }

    public ICommand FixCommand { get; }

    public ICommand FixAllCommand { get; }

    public ICommand SkipCommand { get; }

    public ICommand SkipAllCommand { get; }

    /// <summary>The word is right, now and always. This program remembers it, not Windows.</summary>
    public ICommand KeepCommand { get; }

    public ICommand AgainCommand { get; }

    public ICommand SettingsCommand { get; }

    public ICommand OptionsCommand => Book.SpellingOptionsCommand;

    public override ICommand? DefaultCommand => HasWord ? FixCommand : IsMissing ? null : AgainCommand;

    private ISpelling Spelling => Book.Shell.Host.Spelling;

    public IReadOnlyList<Option<string>> Languages => [.. Offered.Select(l => new Option<string>(l, Loc.Get("Spell_" + l)))];

    public Option<string> Language
    {
        get => Languages.First(l => l.Value == _language.Value);
        set
        {
            if (value is not null && value.Value != _language.Value)
            {
                _language = value;
                // The lines under wrong words follow, in this language, from now on.
                Book.ChangeWords(s => s.SpellLanguage = value.Value == Book.OwnSpellLanguage ? "" : value.Value);
                Begin();
            }
        }
    }

    /// <summary>Windows has no dictionary for this language: what can be done about it is told.</summary>
    public bool IsMissing { get; private set; }

    public string MissingText => Loc.F("Spell_Missing", Loc.Get("Spell_" + _language.Value));

    public bool HasWord => _walk?.Current is not null && !_busy;

    public string Word => _walk?.Current?.Word ?? "";

    /// <summary>Where it stands, with what stands around it.</summary>
    public string Where
    {
        get
        {
            if (_walk?.Current is not { } hit)
            {
                return "";
            }
            int from = Math.Max(0, hit.Start - 40), to = Math.Min(hit.Text.Length, hit.Start + hit.Word.Length + 40);
            var around = (from > 0 ? "…" : "") + hit.Text[from..to].ReplaceLineEndings(" ") + (to < hit.Text.Length ? "…" : "");
            return hit.Cell is { } at ? Loc.F(hit.InNote ? "Spell_InNote" : "Spell_InCell", at, around) : Loc.F("Spell_OnShape", around);
        }
    }

    public ObservableCollection<string> Suggestions { get; } = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    /// <summary>What is written in its place.</summary>
    public string With { get => _with; set => Set(ref _with, value); }

    public string? Result { get => _result; private set => Set(ref _result, value); }

    /// <summary>The user has stopped it on the way: it is not done, and can go on from there.</summary>
    private bool _isStopped;

    public string AgainText => Loc.Get(_isStopped ? "Spell_Continue" : "Spell_Again");

    public bool IsOver => _walk is not null && _walk.Current is null && !_busy;

    private void Begin()
    {
        (_walk, _changed, Result, _isStopped) = (null, 0, null, false);
        Suggestions.Clear();
        IsMissing = !Spelling.Knows(_language.Value);
        if (!IsMissing && Book.IsWorksheet && Book.FinishTyping())
        {
            var known = Book.SheetsModule.Settings.KnownWords.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var language = _language.Value;
            // One cell is no selection: then all of the sheet is meant.
            var where = Book.Place.Areas is [{ } one] && (one.IsSingle || Book.Sheet.MergeAt(one.Row1, one.Col1) == one) ? null : Book.Place.Areas.ToList();
            _walk = new SpellWalk(Editor, Book.Sheet, where, t => Spelling.Check(language, t), w => known.Contains(w));
            Go(_ => { });
            return;
        }
        RaiseAll();
    }

    /// <summary>Does something about the word and goes on to the next one; the window stays alive meanwhile.</summary>
    private void Go(Action<SpellWalk> act) => ShellHost.Watch(GoAsync(act));

    private async Task GoAsync(Action<SpellWalk> act)
    {
        if (_walk is not { } walk || _busy)
        {
            return;
        }
        if (!Book.Book.Sheets.Contains(walk.Sheet))
        {
            Begin();
            return;
        }
        _busy = true;
        RaiseAll();
        try
        {
            act(walk);
            _isStopped = !await Book.Shell.InPiecesAsync(walk.Piece, () => Loc.F("Spell_Busy", (int)(walk.Share * 100)));
        }
        catch (CheckFailedException e)
        {
            // The rule of the cell does not allow the new word: it is told, and the same word is still to be decided about.
            Book.Shell.ShowToast(CheckText.Problem(Editor, walk.Sheet, e.Check, e.At, titled: false));
        }
        finally
        {
            _busy = false;
        }
        Suggestions.Clear();
        if (walk.Current is { } hit)
        {
            foreach (var s in Spelling.Suggest(_language.Value, hit.Word).Where(s => s != hit.Word).Take(5))
            {
                Suggestions.Add(s);
            }
            _with = Suggestions.FirstOrDefault() ?? hit.Word;
            if (hit.Cell is { } at)
            {
                Book.GoTo(walk.Sheet, Area.Of(at.Row, at.Col));
            }
            else
            {
                Book.ChoosePicture(Book.PicturesOf(walk.Sheet).FirstOrDefault(p => p.Drawing.Index == hit.Shape!.Index));
                Book.RevealPicture();
            }
        }
        else
        {
            Result = _isStopped ? Loc.F("Spell_Stopped", (int)(walk.Share * 100)) : _changed > 0 ? Loc.F("Spell_DoneChanged", _changed) : Loc.Get("Spell_Done");
        }
        RaiseAll();
    }

    private void Fix(string with, bool all)
    {
        if (_walk is not { Current: { } hit } || with == hit.Word)
        {
            // Nothing else was written: then it is right as it is.
            Go(w => w.Skip());
            return;
        }
        Go(w => Book.Do(() =>
        {
            if (all)
            {
                _changed += w.FixAll(with);
            }
            else
            {
                w.Fix(with);
                _changed++;
            }
        }, canStop: false));
    }

    private void Keep()
    {
        if (_walk?.Current is { } hit)
        {
            Book.KeepWord(hit.Word);
            Go(w => w.SkipAll());
        }
    }

    public override void SheetChanged()
    {
        if (!_busy && _walk is { } walk && Book.Sheet != walk.Sheet)
        {
            Begin();
        }
    }
}

/// <summary>A word the user wants to have replaced, and with what.</summary>
public sealed record WordPair(string From, string To)
{
    /// <summary>It was taken back once, and waits to be wanted again.</summary>
    public bool IsLeft { get; init; }

    public override string ToString() => $"{From} → {To}" + (IsLeft ? " " + Loc.Get("Words_PairLeft") : "");
}

/// <summary>What the program does about words while somebody types: lines under those that look wrong, and slips that are put right by themselves. All of it can be turned off.</summary>
public sealed class SpellingOptionsPanel : PanelViewModel
{
    private const int MostPairs = 500;

    private string _from = "";
    private string _to = "";
    private string? _problem;
    private bool _isLearning;

    public SpellingOptionsPanel(WorkbookViewModel book)
        : base(book, "Words_Title")
    {
        AddCommand = new RelayCommand(Add, () => _from.Trim().Length > 0 && _to.Trim().Length > 0);
        DropPairCommand = new RelayCommand(() => Drop(s => s.WordPairs, Pair!.From + "\t" + Pair.To), () => Pair is not null);
        DropLeftCommand = new RelayCommand(() => Drop(s => s.LeftWords, Left!), () => Left is not null);
        DropKnownCommand = new RelayCommand(() => Drop(s => s.KnownWords, Known!), () => Known is not null);
        PanelCommand = book.SpellingCommand;
        book.Shell.Host.Words.Learned += Learned;
        // Whether there is a dictionary may not have been asked yet.
        book.AskAbout(this, ["?"]);
        Read();
    }

    /// <summary>The two switches at the top are what most people come for, and not the fields further down.</summary>
    public override bool StartsAtTop => true;

    /// <summary>Everything counts at once; only a word that is half written would be lost, and that is no loss.</summary>
    public override bool IsEntered => true;

    public ICommand AddCommand { get; }

    public ICommand DropPairCommand { get; }

    public ICommand DropLeftCommand { get; }

    public ICommand DropKnownCommand { get; }

    /// <summary>The panel that goes from word to word.</summary>
    public ICommand PanelCommand { get; }

    public override ICommand? DefaultCommand => AddCommand;

    private SheetsSettings Settings => Book.SheetsModule.Settings;

    // ---- Lines under wrong words ----

    public bool Marks
    {
        get => Settings.MarksWords;
        set
        {
            Book.ChangeWords(s => s.MarksWords = value);
            Ask();
        }
    }

    public IReadOnlyList<Option<string>> Languages => [new("", Loc.F("Words_OwnLanguage", Loc.Get("Spell_" + Book.OwnSpellLanguage))), .. SpellingPanel.Offered.Select(l => new Option<string>(l, Loc.Get("Spell_" + l)))];

    public Option<string> Language
    {
        get => Languages.FirstOrDefault(l => l.Value == Settings.SpellLanguage) ?? Languages[0];
        set
        {
            if (value is not null && value.Value != Settings.SpellLanguage)
            {
                Book.ChangeWords(s => s.SpellLanguage = value.Value);
                Ask();
            }
        }
    }

    /// <summary>Why no word gets a line although it is turned on; null when all is well.</summary>
    public string? State => !Marks ? null
        : Book.Shell.Host.Words.Has(Book.SpellLanguage) == false ? Loc.F("Words_StateMissing", Loc.Get("Spell_" + Book.SpellLanguage))
        : Book.LooksForeign ? Loc.F("Words_StateForeign", Loc.Get("Spell_" + Book.SpellLanguage)) : null;

    private void Ask()
    {
        Book.AskAbout(this, ["?"]);
        RaiseAll();
    }

    private void Learned() => Raise(nameof(State));

    // ---- What is put right ----

    public bool Corrects
    {
        get => Settings.CorrectsWords;
        set
        {
            Book.ChangeWords(s => s.CorrectsWords = value);
            Raise();
        }
    }

    public bool Capitals
    {
        get => Settings.CorrectsCapitals;
        set
        {
            Book.ChangeWords(s => s.CorrectsCapitals = value);
            Raise();
        }
    }

    public string From { get => _from; set => Type(ref _from, value); }

    public string To { get => _to; set => Type(ref _to, value); }

    private void Type(ref string field, string value)
    {
        if (Set(ref field, value))
        {
            Problem = null;
        }
    }

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    public ObservableCollection<WordPair> Pairs { get; } = [];

    public WordPair? Pair { get; set => Set(ref field, value); }

    public bool HasPairs => Pairs.Count > 0;

    /// <summary>What the user has taken back: it is not put right any more.</summary>
    public ObservableCollection<string> LeftWords { get; } = [];

    public string? Left { get; set => Set(ref field, value); }

    public bool HasLeft => LeftWords.Count > 0;

    /// <summary>What the user has said is right.</summary>
    public ObservableCollection<string> KnownWords { get; } = [];

    public string? Known { get; set => Set(ref field, value); }

    public bool HasKnown => KnownWords.Count > 0;

    private void Read()
    {
        // Choosing in a list that is being filled anew would tell of choices nobody has made.
        _isLearning = true;
        Fill(Pairs, Settings.WordPairs.Select(p => p.Split('\t')).Where(p => p.Length == 2).Select(p => new WordPair(p[0], p[1]) { IsLeft = Book.SheetsModule.IsLeftWord(p[0]) }));
        Fill(LeftWords, Settings.LeftWords);
        Fill(KnownWords, Settings.KnownWords);
        (Pair, Left, Known) = (null, null, null);
        _isLearning = false;
        RaiseAll();

        // The latest ones first.
        static void Fill<T>(ObservableCollection<T> list, IEnumerable<T> all)
        {
            list.Clear();
            foreach (var one in all.Reverse())
            {
                list.Add(one);
            }
        }
    }

    private void Add()
    {
        var (from, to) = (_from.Trim(), _to.Trim());
        if (!AutoCorrect.IsPair(from, to))
        {
            Problem = Loc.F("Words_NoPair", AutoCorrect.LongestFrom, AutoCorrect.LongestTo);
            return;
        }
        if (Settings.WordPairs.Count >= MostPairs)
        {
            Problem = Loc.F("Words_TooMany", MostPairs);
            return;
        }
        Book.ChangeWords(s =>
        {
            s.WordPairs.RemoveAll(p => string.Equals(p.Split('\t')[0], from, StringComparison.OrdinalIgnoreCase));
            s.WordPairs.Add(from + "\t" + to);
            // Whoever asks for it now wants it, also when it was taken back before.
            s.LeftWords.RemoveAll(w => string.Equals(w, from, StringComparison.OrdinalIgnoreCase));
        });
        (_from, _to, Problem) = ("", "", null);
        Read();
        Book.Shell.ShowToast(Loc.F("Words_Added", from, to));
    }

    private void Drop(Func<SheetsSettings, List<string>> list, string what)
    {
        Book.ChangeWords(s => list(s).Remove(what));
        Read();
    }

    /// <summary>Something was put right or taken back meanwhile.</summary>
    public override void ContentChanged()
    {
        if (!_isLearning && (LeftWords.Count != Settings.LeftWords.Count || KnownWords.Count != Settings.KnownWords.Count))
        {
            Read();
        }
        else
        {
            Raise(nameof(State));
        }
    }

    public override void SheetChanged() => Raise(nameof(State));

    public override void PlaceChanged()
    {
    }

    public override void Closed()
    {
        Book.Shell.Host.Words.Learned -= Learned;
        Book.AskAbout(this, []);
    }
}
