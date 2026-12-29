// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Common.Editing;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Filling after an example, lists of one's own, and spelling: the panel, the lines under wrong words, and what is put right by itself.</summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>Fills the column of the active cell after the examples in it, at once.</summary>
    public ICommand FlashCommand { get; private set; } = null!;

    public ICommand FlashPanelCommand { get; private set; } = null!;

    public ICommand OwnListsCommand { get; private set; } = null!;

    public ICommand SpellingCommand { get; private set; } = null!;

    /// <summary>Whether wrong words get a line, and what is put right by itself.</summary>
    public ICommand SpellingOptionsCommand { get; private set; } = null!;

    private void MakeWordCommands()
    {
        FlashCommand = new RelayCommand(() => FillByExample(), () => IsWorksheet);
        FlashPanelCommand = new RelayCommand(() => Open(new FlashPanel(this)), () => IsWorksheet);
        OwnListsCommand = new RelayCommand(() => Open(new OwnListsPanel(this)), () => IsWorksheet);
        SpellingCommand = new RelayCommand(() => Open(new SpellingPanel(this)), () => IsWorksheet);
        SpellingOptionsCommand = new RelayCommand(() => Open(new SpellingOptionsPanel(this)));
        WordsHowCommand = new RelayCommand(() =>
        {
            WordsNotice = null;
            SpellingCommand.Execute(null);
        }, () => IsWorksheet);
        CloseWordsNoticeCommand = new RelayCommand(() => WordsNotice = null);
        WordHelp = new WordHelp(this, _ => true);
        // What will be a formula or a number is none of the dictionary's business, and nor is what cannot be changed.
        CellWordHelp = new WordHelp(this, t => t[0] is not ('=' or '+' or '-' or '@') && !LooksForeign && (IsTyping || !Shell.IsAway && Editor.MayPutRight(_sheet, Place.Active))) { IsOfCell = true };
        // The bar above the sheet shows another cell then, or the same one, locked by now.
        PlaceChanged += CellWordHelp.Tell;
        ContentChanged += CellWordHelp.Tell;
        Shell.Host.Words.Learned += OnWordsLearned;
        Book.History.Changed += OnCorrectionStep;
        TakeOwnLists();
    }

    /// <summary>Lists made in another window count at once, too.</summary>
    internal void TakeOwnLists() => Editor.OwnLists = [.. SheetsModule.Settings.FillLists.Select(l => l.Split('\n')).Where(l => l.Length > 1)];

    /// <summary>What the last filling has put into a column: as long as it is there unchanged, it is no example.</summary>
    private (Sheet Sheet, int Column, Dictionary<int, string> Rows)? _flashed;

    internal IReadOnlyDictionary<int, string>? FlashedIn(Sheet sheet, int column) => _flashed is { } f && f.Sheet == sheet && f.Column == column ? f.Rows : null;

    /// <summary>Fills by example; when that cannot be, the reason is told below the sheet.</summary>
    internal ExamplePlan? FillByExample()
    {
        if (!FinishTyping())
        {
            return null;
        }
        ExamplePlan? plan = null;
        // After Enter the cell below the example is the active one: it is the same column.
        var at = Place.Active;
        var known = FlashedIn(Sheet, at.Col);
        if (!Do(() => plan = Editor.FillByExample(Sheet, at, known)) || plan is null)
        {
            return null;
        }
        var rows = known is null ? [] : new Dictionary<int, string>(known.Where(k => Editor.Shown(Sheet, k.Key, at.Col) == k.Value));
        foreach (var (row, _) in plan.Rows)
        {
            rows[row] = Editor.Shown(Sheet, row, at.Col);
        }
        _flashed = (Sheet, at.Col, rows);
        Shell.ShowToast(plan.Missing > 0 ? Loc.F("Flash_DoneSome", plan.Rows.Count, plan.Missing) : Loc.F("Flash_Done", plan.Rows.Count));
        return plan;
    }

    // ---- Lines under wrong words ----

    /// <summary>What boxes for texts are told about their words.</summary>
    public WordHelp WordHelp { get; private set; } = null!;

    /// <summary>The same for the boxes one types into a cell with.</summary>
    public WordHelp CellWordHelp { get; private set; } = null!;

    /// <summary>Wrong words get a line.</summary>
    public bool MarksWords => SheetsModule.Settings.MarksWords;

    /// <summary>Something is being typed into a cell.</summary>
    private bool IsTyping => _view?.Grid.Editor.Session is not null;

    /// <summary>The language the words are looked up in.</summary>
    internal string SpellLanguage => SheetsModule.Settings.SpellLanguage is var chosen && SpellingPanel.Offered.Contains(chosen) ? chosen : OwnSpellLanguage;

    /// <summary>That of the program.</summary>
    internal string OwnSpellLanguage => Book.Culture.TwoLetterISOLanguageName == "hu" ? "hu-HU" : "en-US";

    /// <summary>The words of a text that get a line; <paramref name="isKnown"/> is false when the dictionary has not seen it yet.</summary>
    internal IReadOnlyList<(int Start, int Length)> WrongIn(string text, out bool isKnown)
    {
        isKnown = true;
        if (!MarksWords || WordRules.Count(text) == 0)
        {
            return [];
        }
        var language = SpellLanguage;
        if (Shell.Host.Words.Known(language, text) is not { } wrong)
        {
            isKnown = false;
            return [];
        }
        return wrong.Count == 0 ? wrong : [.. wrong.Where(w => w.Start >= 0 && w.Start + w.Length <= text.Length && WordRules.IsMarked(text, w.Start, w.Length, language) && !SheetsModule.IsKnownWord(text.Substring(w.Start, w.Length)))];
    }

    /// <summary>These texts are to be seen, and nothing is known about them yet.</summary>
    internal void AskAbout(object who, IEnumerable<string> texts) => Shell.Host.Words.Want(who, SpellLanguage, MarksWords ? [.. texts.Distinct()] : []);

    /// <summary>For screen readers, who do not see the lines.</summary>
    private string SpokenWords(int row, int col)
    {
        if (_sheet.Cells.Get(row, col) is not { Formula: null, Constant: { IsText: true, Text: var text } } || LooksForeign || WrongIn(text, out _) is not { Count: > 0 } wrong || !Editor.MayPutRight(_sheet, new CellPos(row, col)))
        {
            return "";
        }
        return Loc.F("Words_Spoken", string.Join(", ", wrong.Take(5).Select(w => text.Substring(w.Start, w.Length))));
    }

    /// <summary>Other words get a line than before, whatever the dictionary says.</summary>
    internal event Action? WordsChanged;

    private void TellWords()
    {
        WordsChanged?.Invoke();
        WordHelp.Tell();
        CellWordHelp.Tell();
    }

    /// <summary>Whether one of these texts has been looked at by now.</summary>
    internal bool IsAnyKnown(IEnumerable<string> texts)
    {
        var language = SpellLanguage;
        return texts.Any(t => Shell.Host.Words.Known(language, t) is not null);
    }

    /// <summary>The first word of a cell that looks wrong, wherever it is seen: letters one below the other have no line, and a long text may be cut off.</summary>
    internal WordSpot? FirstWrong(CellPos at)
    {
        if (LooksForeign || _sheet.Cells.Get(at.Row, at.Col) is not { Formula: null, Constant: { IsText: true, Text: var text } } || WrongIn(text, out _) is not [var first, ..] || !Editor.MayPutRight(_sheet, at))
        {
            return null;
        }
        return new WordSpot(at, text, first.Start, text.Substring(first.Start, first.Length));
    }

    /// <summary>Settings about words are for all windows: each of them shows it.</summary>
    internal void ChangeWords(Action<SheetsSettings> change)
    {
        SheetsModule.ChangeSettings(change);
        foreach (var other in Shell.Host.Windows.Select(w => w.ViewModel.Document).OfType<WorkbookViewModel>())
        {
            other.TellWords();
        }
    }

    /// <summary>The word is right, now and always. This program remembers it, not Windows.</summary>
    internal void KeepWord(string word)
    {
        const int MostWords = 5000;
        ChangeWords(s =>
        {
            s.KnownWords.RemoveAll(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase));
            s.KnownWords.Add(word);
            s.KnownWords.RemoveRange(0, Math.Max(0, s.KnownWords.Count - MostWords));
        });
        Shell.ShowToast(Loc.F("Words_Kept", word));
    }

    /// <summary>Writes something else in the place of a word with a line.</summary>
    internal bool PutRight(Sheet sheet, WordSpot spot, string with)
    {
        try
        {
            var isDone = false;
            return Do(() => isDone = Editor.PutRight(sheet, spot.At, spot.Text, spot.Start, spot.Word, with)) && isDone;
        }
        catch (CheckFailedException e)
        {
            Shell.ShowToast(CheckText.Problem(Editor, sheet, e.Check, e.At, titled: false));
            return false;
        }
    }

    /// <summary>What may have been meant; the user waits for the menu, so not for long. Null when the dictionary has not answered by then.</summary>
    internal IReadOnlyList<string>? SuggestionsFor(string word)
    {
        const int Most = 5, Patience = 1500;
        var language = SpellLanguage;
        return Shell.Host.Words.Ask<IReadOnlyList<string>?>(s => [.. s.Suggest(language, word).Where(x => x != word).Take(Most)], Patience, null);
    }

    // ---- A sheet in another language ----

    /// <summary>What has been seen of the words of a sheet, with the dictionary of one language.</summary>
    private sealed class SeenWords(string language)
    {
        public string Language => language;

        /// <summary>So many texts tell what language a sheet is in.</summary>
        private const int Enough = 1000;

        /// <summary>Fewer words tell nothing.</summary>
        private const int Least = 24;

        private readonly HashSet<string> _texts = [];
        private int _words;
        private int _wrong;

        public bool IsForeign => _words >= Least && _wrong * 2 > _words;

        public void Add(string text, int wrong)
        {
            if (_texts.Count < Enough && _texts.Add(text))
            {
                (_words, _wrong) = (_words + WordRules.Count(text), _wrong + wrong);
            }
        }
    }

    private readonly Dictionary<Sheet, SeenWords> _seenWords = [];

    /// <summary>Counts the words of a text that is to be seen.</summary>
    internal void Saw(Sheet sheet, string text, int wrong)
    {
        var language = SpellLanguage;
        (_seenWords.TryGetValue(sheet, out var seen) && seen.Language == language ? seen : _seenWords[sheet] = new SeenWords(language)).Add(text, wrong);
    }

    /// <summary>Most words of the sheet in front are unknown: it is in another language than the dictionary, and lines under all of them would tell nothing.</summary>
    public bool LooksForeign => _seenWords.TryGetValue(_sheet, out var seen) && seen.Language == SpellLanguage && seen.IsForeign;

    // ---- No dictionary ----

    private bool _hasTypedWords;

    /// <summary>Said once, and never again: why nothing gets a line.</summary>
    public string? WordsNotice { get; private set => Set(ref field, value); }

    /// <summary>What can be done about it.</summary>
    public ICommand WordsHowCommand { get; private set; } = null!;

    public ICommand CloseWordsNoticeCommand { get; private set; } = null!;

    private void OnWordsLearned() => TellMissing();

    /// <summary>Whoever only looks at a file is not told: it matters to those who type.</summary>
    private void TellMissing()
    {
        var language = SpellLanguage;
        if (_hasTypedWords && MarksWords && Shell.Host.Words.Has(language) == false && !SheetsModule.Settings.ToldMissing.Contains(language))
        {
            SheetsModule.ChangeSettings(s => s.ToldMissing.Add(language));
            WordsNotice = MissingText(_missingWords = language);
        }
    }

    /// <summary>The language the notice is about.</summary>
    private string? _missingWords;

    private static string MissingText(string language) => Loc.F("Words_Missing", Loc.Get("Spell_" + language));

    // ---- What is put right by itself ----

    /// <summary>What was put right in a cell, or in the note of one. As long as the same stands there, the user can get back what was typed.</summary>
    /// <param name="Sheet">The sheet.</param>
    /// <param name="At">The cell.</param>
    /// <param name="Typed">What was typed.</param>
    /// <param name="Text">What stands there now.</param>
    /// <param name="Changes">The words.</param>
    /// <param name="Step">The number of the step.</param>
    internal sealed record Correction(Sheet Sheet, CellPos At, string Typed, string Text, IReadOnlyList<WordChange> Changes, long Step)
    {
        /// <summary>It was typed into all of these at once; null for the one cell.</summary>
        public IReadOnlyList<Area>? Areas { get; init; }

        public bool InNote { get; init; }

        /// <summary>The cell itself. After rows were put in or sorted another one stands there, which nobody has put right although it may say the same.</summary>
        public Cell? Cell { get; init; }
    }

    private const int MostCorrections = 200;

    private readonly List<Correction> _corrections = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Step, IReadOnlyList<WordChange>> _changesOf = [];

    /// <summary>The state of the workbook in which the last correction is still shown.</summary>
    private long _correctedPosition = -1;

    private AutoCorrect Slips
    {
        get
        {
            var language = SpellLanguage;
            // Hardly ever asked: only about a word that is a slip already.
            return new AutoCorrect(language, SheetsModule.WordPairs, SheetsModule.IsLeftWord, word => SheetsModule.IsKnownWord(word) ? true : Shell.Host.Words.Has(language) == false ? null : Shell.Host.Words.Ask(s => s.Knows(language) ? s.Check(language, word).Count == 0 : (bool?)null, 500, null))
            {
                WithCapitals = SheetsModule.Settings.CorrectsCapitals,
            };
        }
    }

    /// <summary>What was put right in a cell with the last thing that was done; it has a line then.</summary>
    internal IReadOnlyList<WordChange>? JustCorrected(Sheet sheet, int row, int col) =>
        _correctedPosition == Book.History.Position && _corrections is [.., { InNote: false } last] && last.Sheet == sheet && last.At == new CellPos(row, col) ? last.Changes : null;

    /// <summary>The last thing that was done was putting something right.</summary>
    internal bool HasJustCorrected => _correctedPosition == Book.History.Position;

    /// <summary>What was put right in a cell, when it still stands there.</summary>
    internal Correction? CorrectionAt(CellPos at) => _corrections.FindLast(c => !c.InNote && c.Sheet == _sheet && (c.At == at || c.Areas?.Any(a => a.Contains(at)) == true) && Stands(c, at));

    private static bool Stands(Correction c, CellPos at) => c.Cell is not null && ReferenceEquals(c.Sheet.Cells.Get(c.At.Row, c.At.Col), c.Cell) && c.Sheet.Cells.Get(at.Row, at.Col) is { Formula: null, Constant.IsText: true } cell && cell.Constant.Text == c.Text;

    /// <summary>Somebody writes again what was put right at the same place: that is how it is meant, and it is said that it stays.</summary>
    /// <param name="before">What was put right there.</param>
    /// <param name="typed">What is written now.</param>
    private void LeaveIfMeant(Correction? before, string typed)
    {
        if (before is not null)
        {
            // Whole words: "Kov" is in "Kovács", and whoever goes on writing there has said nothing about it.
            var (now, then) = (AutoCorrect.WordsOf(typed), AutoCorrect.WordsOf(before.Text));
            Leave([.. before.Changes.Where(c => now.Contains(c.From) && !then.Contains(c.From))]);
        }
    }

    /// <summary>Something was typed into a cell, and stands there now: slips in it are put right, as a step of its own.</summary>
    /// <param name="s">Where.</param>
    /// <param name="typed">What.</param>
    /// <param name="areas">Into all of these; null for the one cell.</param>
    private void AfterTyping(EditSession s, string typed, IReadOnlyList<Area>? areas)
    {
        const long MostCells = 10_000;
        if (typed.Length == 0)
        {
            return;
        }
        var at = Matrix.Sheets.Editing.Editor.Owner(s.Sheet, new CellPos(s.Row, s.Col));
        if (SheetsModule.Settings.CorrectsWords && !IsTogether && (areas is null || areas.Sum(a => a.Count) <= MostCells))
        {
            LeaveIfMeant(_corrections.FindLast(c => !c.InNote && c.Sheet == s.Sheet && c.At == at && c.Text == s.Before), typed);
            if (Editor.CorrectionFor(s.Sheet, at, typed, s.Before, Slips) is { } corrected && Correct(() => Editor.CorrectTyped(s.Sheet, at, areas, corrected.Text), corrected))
            {
                if (s.Sheet == _sheet)
                {
                    GrowColumns(areas ?? Touched(at.Row, at.Col));
                }
                Remember(new Correction(s.Sheet, at, typed, corrected.Text, corrected.Changes, Book.History.UndoNumber) { Areas = areas, Cell = s.Sheet.Cells.Get(at.Row, at.Col) });
            }
        }
        if (MarksWords && WordRules.Count(typed) > 0)
        {
            _hasTypedWords = true;
            TellMissing();
        }
    }

    /// <summary>Does it, and tells what was done. When it cannot be, what was typed is there already, and that is good enough.</summary>
    private bool Correct(Action correct, CorrectedText corrected)
    {
        var last = Book.History.LastNumber;
        try
        {
            Work(() =>
            {
                correct();
                return true;
            }, patience: ShellViewModel.TypingPatience);
        }
        catch (Exception e) when (e is EditRefusedException or CheckFailedException or CalledOffException)
        {
            return false;
        }
        if (Book.History.Next(false) is not { Name: Editor.AutoCorrectStep } step || step.Number <= last)
        {
            return false;
        }
        _changesOf.AddOrUpdate(step, corrected.Changes);
        Shell.ShowToast(corrected.Changes is [var one] ? Loc.F("Words_Corrected", one.From, one.To) : Loc.F("Words_CorrectedMany", corrected.Changes.Count, string.Join(", ", corrected.Changes.Take(3).Select(c => $"{c.From} → {c.To}"))));
        return true;
    }

    private void Remember(Correction c)
    {
        _corrections.RemoveAll(x => x.Sheet == c.Sheet && x.At == c.At && x.InNote == c.InNote);
        _corrections.Add(c);
        _corrections.RemoveRange(0, Math.Max(0, _corrections.Count - MostCorrections));
        if (!c.InNote)
        {
            _correctedPosition = Book.History.Position;
            WordsChanged?.Invoke();
        }
    }

    /// <summary>The same for a note that has just been written.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="at">The cell of the note.</param>
    /// <param name="typed">What stands in the note now.</param>
    /// <param name="before">What stood there before.</param>
    internal void CorrectNote(Sheet sheet, CellPos at, string typed, string before)
    {
        if (!SheetsModule.Settings.CorrectsWords || IsTogether)
        {
            return;
        }
        LeaveIfMeant(_corrections.FindLast(c => c.InNote && c.Sheet == sheet && c.At == at && c.Text == before), typed);
        if (Slips.Of(typed, before) is { } corrected && Correct(() => Editor.CorrectNote(sheet, at, corrected.Text), corrected))
        {
            Remember(new Correction(sheet, at, typed, corrected.Text, corrected.Changes, Book.History.UndoNumber) { InNote = true });
        }
    }

    /// <summary>A correction was taken back, or done again after that.</summary>
    private void OnCorrectionStep(Step step)
    {
        if (step.Name != Editor.AutoCorrectStep || !_changesOf.TryGetValue(step, out var changes))
        {
            return;
        }
        var isDone = step.IsDone;
        Shell.OnScreen(() =>
        {
            if (!isDone)
            {
                Leave(changes);
            }
            else if (changes.Any(c => SheetsModule.IsLeftWord(c.From)))
            {
                ChangeWords(s => s.LeftWords.RemoveAll(w => changes.Any(c => string.Equals(c.From, w, StringComparison.OrdinalIgnoreCase))));
            }
        });
    }

    /// <summary>These words are not put right any more.</summary>
    private void Leave(IReadOnlyList<WordChange> changes)
    {
        const int MostWords = 1000;
        if (changes.Count == 0)
        {
            return;
        }
        ChangeWords(s =>
        {
            foreach (var c in changes)
            {
                s.LeftWords.RemoveAll(w => string.Equals(w, c.From, StringComparison.OrdinalIgnoreCase));
                s.LeftWords.Add(c.From);
            }
            s.LeftWords.RemoveRange(0, Math.Max(0, s.LeftWords.Count - MostWords));
        });
        Shell.ShowToast(Loc.F("Words_Left", string.Join(", ", changes.Take(3).Select(c => $"„{c.From}”"))));
    }

    /// <summary>Puts back what was typed into a cell.</summary>
    internal void TakeBack(Correction c)
    {
        if (Book.History.UndoNumber == c.Step && Book.History.UndoName == Editor.AutoCorrectStep)
        {
            Shell.UndoCommand.Execute(null);
            _corrections.Remove(c);
            return;
        }
        try
        {
            if (Do(() => Book.History.Run("undo.spelling", () =>
            {
                foreach (var at in c.Areas is null ? [c.At] : c.Areas.SelectMany(a => c.Sheet.Cells.In(a)).Select(x => new CellPos(x.Row, x.Col)).Distinct().Where(at => Stands(c, at)).OrderBy(at => at == c.At).ToList())
                {
                    Editor.WriteWords(c.Sheet, at, c.Typed);
                }
            })))
            {
                Leave(c.Changes);
                _corrections.Remove(c);
            }
        }
        catch (CheckFailedException e)
        {
            // A rule has been given to the cell since.
            Shell.ShowToast(CheckText.Problem(Editor, c.Sheet, e.Check, e.At, titled: false));
        }
    }

    private void EndWords()
    {
        Shell.Host.Words.Learned -= OnWordsLearned;
        Book.History.Changed -= OnCorrectionStep;
        WordHelp.Dispose();
        CellWordHelp.Dispose();
    }
}
