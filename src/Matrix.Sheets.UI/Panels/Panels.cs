// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>Something to choose from a list, with its text in the user's language.</summary>
public sealed record Option<TValue>(TValue Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>
/// A panel beside the sheet. The sheet stays visible and usable, so every change can be seen at once; there are no
/// separate dialog windows to get lost behind each other.
/// </summary>
public abstract class PanelViewModel(WorkbookViewModel book, string titleKey) : ObservableObject
{
    public WorkbookViewModel Book { get; } = Its(book);

    /// <summary>The commands of the panel are made right after this.</summary>
    private static WorkbookViewModel Its(WorkbookViewModel book)
    {
        RelayCommand.MadeFor(book.Shell);
        return book;
    }

    protected Editor Editor => Book.Editor;

    public virtual string Title => Loc.Get(titleKey);

    /// <summary>The selection has changed.</summary>
    public virtual void PlaceChanged()
    {
    }

    /// <summary>Cells have changed (told with a small delay).</summary>
    public virtual void ContentChanged()
    {
    }

    /// <summary>Another sheet is in front.</summary>
    public virtual void SheetChanged() => PlaceChanged();

    public virtual void LanguageChanged() => RaiseAll();

    /// <summary>The user presses Enter in one of the fields.</summary>
    public virtual ICommand? DefaultCommand => null;

    /// <summary>The keyboard starts at the top of the panel, and not in the field to type into, which would scroll the top away.</summary>
    public virtual bool StartsAtTop => false;

    /// <summary>What the panel tells stands at its top and matters more than what can be set below it: the top is what is seen first.</summary>
    public virtual bool ShowsTop => false;

    /// <summary>What has been typed into the panel and counts without a button being pressed is entered now.</summary>
    public virtual void Commit()
    {
    }

    /// <summary>The keyboard has left a field of the panel.</summary>
    public virtual void FieldLeft()
    {
    }

    /// <summary>
    /// It can be used while several sheets are together: it changes all of them, or only shows something. Any other does not open then, and is closed when sheets come together: what somebody
    /// fills in there could not be entered in the end.
    /// </summary>
    public virtual bool WorksTogether => false;

    /// <summary>What is set or typed there counts at once: nothing is lost when it is closed. In any other panel something may have been filled in that waits for its button.</summary>
    public virtual bool IsEntered => false;

    /// <summary>The keyboard stays in the sheet when the panel opens: one goes on typing there.</summary>
    public bool LeavesKeyboard { get; init; }

    /// <summary>The panel lies over the sheet: there is no room for both beside each other.</summary>
    public bool IsOverSheet
    {
        get;
        internal set
        {
            if (Set(ref field, value))
            {
                RoomChanged();
            }
        }
    }

    /// <summary>The panel has come to lie over the sheet, or beside it.</summary>
    protected virtual void RoomChanged()
    {
    }

    public virtual void Closed()
    {
    }
}

/// <summary>Find and replace.</summary>
public sealed class FindPanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private static string _lastText = "";
    private string _text = "";
    private string _with = "";
    private bool _matchCase;
    private bool _wholeCell;
    private bool _inFormulas;
    private bool _allSheets;
    private string _result = "";
    private ILookup<Sheet, (int Row, int Col)>? _found;

    public FindPanel(WorkbookViewModel book, bool replacing)
        : base(book, replacing ? "Find_ReplaceTitle" : "Find_Title")
    {
        Replacing = replacing;
        _text = _lastText;
        NextCommand = new RelayCommand(() => Go(false), () => Text.Length > 0);
        PreviousCommand = new RelayCommand(() => Go(true), () => Text.Length > 0);
        ReplaceCommand = new RelayCommand(ReplaceOne, () => Text.Length > 0);
        ReplaceAllCommand = new RelayCommand(ReplaceAll, () => Text.Length > 0);
        SwitchCommand = new RelayCommand(() => book.Open(new FindPanel(book, !replacing)));
        _timer.Tick += (_, _) =>
        {
            if (Book.Shell.IsAway)
            {
                // It ticks again.
                return;
            }
            _timer.Stop();
            Search();
        };
        Search();
    }

    public bool Replacing { get; }

    public ICommand NextCommand { get; }

    public ICommand PreviousCommand { get; }

    public ICommand ReplaceCommand { get; }

    public ICommand ReplaceAllCommand { get; }

    public ICommand SwitchCommand { get; }

    public override ICommand? DefaultCommand => NextCommand;

    private FindOptions Options => new(Text) { MatchCase = MatchCase, WholeCell = WholeCell, InFormulas = InFormulas, AllSheets = AllSheets };

    private void Later()
    {
        _timer.Stop();
        _timer.Start();
    }

    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value))
            {
                _lastText = value;
                Later();
            }
        }
    }

    public string With
    {
        get => _with;
        set => Set(ref _with, value);
    }

    public bool MatchCase
    {
        get => _matchCase;
        set
        {
            Set(ref _matchCase, value);
            Later();
        }
    }

    public bool WholeCell
    {
        get => _wholeCell;
        set
        {
            Set(ref _wholeCell, value);
            Later();
        }
    }

    public bool InFormulas
    {
        get => _inFormulas;
        set
        {
            Set(ref _inFormulas, value);
            Later();
        }
    }

    public bool AllSheets
    {
        get => _allSheets;
        set
        {
            Set(ref _allSheets, value);
            Later();
        }
    }

    public string Result
    {
        get => _result;
        private set => Set(ref _result, value);
    }

    public override void ContentChanged() => Search();

    public override void SheetChanged()
    {
        if (!AllSheets)
        {
            Search();
        }
    }

    private void Search()
    {
        const int Most = 100_000;
        var (sheet, options) = (Book.Sheet, Options);
        // Whoever goes on typing the word must not lose a letter.
        var all = Text.Length == 0 || !Book.IsWorksheet ? [] : Book.FindOut(() => Editor.FindAll(sheet, options).Take(Most + 1).ToList(), ShellViewModel.TypingPatience) ?? [];
        _found = all.Take(3000).ToLookup(x => x.Sheet, x => (x.Row, x.Col));
        Result = Text.Length == 0 ? "" : all.Count == 0 ? Loc.Get("Find_None") : all.Count > Most ? Loc.F("Find_Many", Most) : Loc.F("Find_Count", all.Count);
        Book.SheetView.Grid.RedrawOverlay();
    }

    public IEnumerable<(int Row, int Col)> MatchesOn(Sheet sheet) => _found?[sheet] ?? [];

    private void Go(bool back)
    {
        _timer.Stop();
        Search();
        if (Book.FinishTyping() && Editor.FindNext(Book.Sheet, Book.Place.Active, Options, back) is { } hit)
        {
            Book.GoTo(hit.Sheet, Area.Of(hit.Row, hit.Col));
        }
    }

    private void ReplaceOne()
    {
        // The first press only goes to the next match, so the user sees what will be replaced.
        var at = Book.Place.Active;
        if (!Editor.FindAll(Book.Sheet, Options with { AllSheets = false }).Contains((Book.Sheet, at.Row, at.Col)))
        {
            Go(false);
            return;
        }
        Book.Do(() =>
        {
            try
            {
                Editor.Replace(Book.Sheet, at.Row, at.Col, Options with { InFormulas = true }, With);
            }
            catch (FormulaException)
            {
                Book.Shell.ShowToast(Loc.Get("Find_WouldBreak"));
            }
        });
        Go(false);
    }

    private void ReplaceAll()
    {
        if (Book.Do(() =>
        {
            var (changed, failed) = Editor.ReplaceAll(Book.Sheet, Options, With);
            Book.Shell.ShowToast(failed > 0 ? Loc.F("Find_ReplacedSome", changed, failed) : Loc.F("Find_Replaced", changed));
        }))
        {
            Search();
        }
    }

    public override void Closed()
    {
        _timer.Stop();
        Book.SheetView.Grid.RedrawOverlay();
    }
}

/// <summary>Row height or column width in numbers.</summary>
public sealed class SizePanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private string _text = "";

    public SizePanel(WorkbookViewModel book, bool rows)
        : base(book, rows ? "Size_RowsTitle" : "Size_ColsTitle")
    {
        Rows = rows;
        ApplyCommand = new RelayCommand(Apply);
        AutoCommand = new RelayCommand(() => book.AutoSizeCommand.Execute(rows ? "rows" : "cols"));
        Read();
    }

    public bool Rows { get; }

    public string Hint => Loc.Get(Rows ? "Size_RowsHint" : "Size_ColsHint");

    public ICommand ApplyCommand { get; }

    public ICommand AutoCommand { get; }

    public override ICommand? DefaultCommand => ApplyCommand;

    public string Where => Loc.F(Rows ? "Size_RowsWhere" : "Size_ColsWhere", Rows ? Span(Book.Place.Area.Row1 + 1, Book.Place.Area.Row2 + 1) : Span(A1.Col(Book.Place.Area.Col1), A1.Col(Book.Place.Area.Col2)));

    private static string Span(object a, object b) => a.Equals(b) ? $"{a}" : $"{a}–{b}";

    public string Text
    {
        get => _text;
        set => Set(ref _text, value);
    }

    private void Read()
    {
        var sheet = Book.Sheet;
        var a = Book.Place.Area;
        var size = Rows ? sheet.Cells.Props(a.Row1).Height ?? Book.SheetView.Grid.Metrics.HeightFor(Book.SheetView.Grid.Metrics.RowHeight(a.Row1)) : sheet.ColumnAt(a.Col1)?.Width ?? sheet.DefaultColWidth;
        Text = Math.Round(size, 2).ToString("0.##", sheet.Book.Culture);
        Raise(nameof(Where));
    }

    public override void PlaceChanged()
    {
        if (Book.IsWorksheet)
        {
            Read();
        }
    }

    public override void ContentChanged() => PlaceChanged();

    private void Apply()
    {
        if (!double.TryParse(Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0 || v > (Rows ? 409 : 255))
        {
            Book.Shell.ShowToast(Loc.F("Size_Wrong", Rows ? 409 : 255));
            return;
        }
        var a = Book.Place.Area;
        if (Rows)
        {
            Book.SetHeight((a.Row1, a.Row2), v);
        }
        else
        {
            Book.SetWidth((a.Col1, a.Col2), v);
        }
    }
}

/// <summary>Name and colour of the sheet.</summary>
public sealed class SheetPanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private string _name;
    private string _kept;
    private string? _problem;

    public SheetPanel(WorkbookViewModel book)
        : base(book, "Sheet_Title")
    {
        _name = _kept = book.Sheet.Name;
        RenameCommand = new RelayCommand(Rename);
        ColorCommand = new RelayCommand(c => Book.DoEach(sheet => Editor.SetTabColor(sheet, Convert.ToInt32(c, CultureInfo.InvariantCulture) is >= 0 and var v ? new Rgb(v) : null)));
    }

    public ICommand RenameCommand { get; }

    public ICommand ColorCommand { get; }

    public override ICommand? DefaultCommand => RenameCommand;

    public string Name
    {
        get => _name;
        set
        {
            Set(ref _name, value);
            Problem = null;
        }
    }

    public string? Problem
    {
        get => _problem;
        private set => Set(ref _problem, value);
    }

    public override void SheetChanged() => Name = _kept = Book.Sheet.Name;

    /// <summary>The sheet may have got its old name back.</summary>
    public override void ContentChanged()
    {
        if (Book.Sheet.Name != _kept)
        {
            SheetChanged();
        }
    }

    private void Rename()
    {
        if (Editor.SheetNameProblem(Book.Book, Name, Book.Sheet) is { } key)
        {
            Problem = Loc.F(key, Name);
            return;
        }
        if (Book.Do(() => Editor.RenameSheet(Book.Sheet, Name)))
        {
            SheetChanged();
            Book.Shell.ShowToast(Loc.F("Sheet_Renamed", Name));
        }
    }
}

/// <summary>All functions, to be searched by name or by what they do.</summary>
public sealed class FunctionsPanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private string _search = "";
    private Option<FunctionCategory?> _category;
    private Suggestion? _chosen;

    public FunctionsPanel(WorkbookViewModel book)
        : base(book, "Fn_Title")
    {
        _category = Categories[0];
        InsertCommand = new RelayCommand(Insert, () => Chosen is not null);
        Refresh();
    }

    public ICommand InsertCommand { get; }

    public override ICommand? DefaultCommand => InsertCommand;

    public IReadOnlyList<Option<FunctionCategory?>> Categories =>
        [new(null, Loc.Get("Fn_All")), .. Enum.GetValues<FunctionCategory>().Where(c => FunctionTable.All.Any(f => f.Category == c)).Select(c => new Option<FunctionCategory?>(c, Loc.Get("FnCategory_" + c)))];

    public Option<FunctionCategory?> Category
    {
        get => _category;
        set
        {
            if (value is not null && Set(ref _category, value))
            {
                Refresh();
            }
        }
    }

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
            {
                Refresh();
            }
        }
    }

    public IReadOnlyList<Suggestion> Items { get; private set; } = [];

    public Suggestion? Chosen
    {
        get => _chosen;
        set => Set(ref _chosen, value);
    }

    private void Refresh()
    {
        Items = FunctionHelp.Browse(_search.Trim(), _category.Value, Editor.Syntax.Hungarian);
        Chosen = Items.Count > 0 ? Items[0] : null;
        Raise(nameof(Items));
    }

    public override void LanguageChanged()
    {
        _category = Categories[0];
        Refresh();
        RaiseAll();
    }

    private void Insert()
    {
        if (Chosen is { } f && Book.IsWorksheet)
        {
            Book.SheetView.Grid.Editor.InsertFunction(f.Name);
        }
    }
}

/// <summary>A formula whose result differs from the one stored in the file.</summary>
public sealed record DifferenceItem(Sheet Sheet, int Row, int Col, string Where, string Stored, string Own);

/// <summary>Compares this program's results with those Excel stored in the file.</summary>
public sealed class ComparePanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private readonly int _total;
    private readonly int _compared;

    public ComparePanel(WorkbookViewModel book, List<(Sheet Sheet, int Row, int Col, CellValue Stored, CellValue Own)> found, int compared)
        : base(book, "Compare_Title")
    {
        string Text(CellValue v) => v.IsText ? v.Text : NumberFormat.For("General").Format(v, book.Book.Culture).Text;
        _total = found.Count;
        _compared = compared;
        Items = [.. found.Take(1000).Select(f => new DifferenceItem(f.Sheet, f.Row, f.Col, $"{f.Sheet.Name}!{A1.Cell(f.Row, f.Col)}", Text(f.Stored), Text(f.Own)))];
        GoCommand = new RelayCommand(i => book.GoTo(((DifferenceItem)i!).Sheet, Area.Of(((DifferenceItem)i).Row, ((DifferenceItem)i).Col)));
    }

    public IReadOnlyList<DifferenceItem> Items { get; }

    public ICommand GoCommand { get; }

    public string Summary
    {
        get
        {
            var unknown = Book.Book.Calculator.CountOfUncalculated;
            var text = _compared == 0 ? Loc.Get("Compare_Nothing") : _total == 0 ? Loc.F("Compare_Same", _compared) : Loc.F("Compare_Different", _total);
            return unknown > 0 ? text + " " + Loc.F("Notice_Uncalculated", unknown) : text;
        }
    }
}

/// <summary>The format of the selected cells in detail; every choice applies at once.</summary>
public sealed class FormatPanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private FormatChoice _choice = new(FormatKind.General);
    private LineStyle _line = LineStyle.Thin;
    private int _lineColor = -1;
    private bool _reading;

    public FormatPanel(WorkbookViewModel book)
        : base(book, "Format_Title")
    {
        FewerCommand = new RelayCommand(() => Decimals--, () => Decimals > 0);
        MoreCommand = new RelayCommand(() => Decimals++, () => Decimals < 15);
        ApplyCodeCommand = new RelayCommand(ApplyCode);
        BorderCommand = new RelayCommand(k => Book.DoEach(sheet => Editor.SetBorders(sheet, Book.Place.Areas, (BorderKind)k!, _line, _lineColor < 0 ? null : new Rgb(_lineColor))));
        LineColorCommand = new RelayCommand(c =>
        {
            _lineColor = Convert.ToInt32(c, CultureInfo.InvariantCulture);
            Raise(nameof(LineColor));
        });
        TurnCommand = new RelayCommand(t => Book.Style(new StyleChange { Rotation = (int)t! }));
        ProtectCommand = Book.ProtectCommand;
        Read();
    }

    public ICommand FewerCommand { get; }

    public ICommand MoreCommand { get; }

    public ICommand ApplyCodeCommand { get; }

    public ICommand BorderCommand { get; }

    public ICommand LineColorCommand { get; }

    public ICommand TurnCommand { get; }

    public ICommand ProtectCommand { get; }

    /// <summary>On a protected sheet the cells cannot be written into.</summary>
    public bool IsShut
    {
        get => Book.Look.Locked;
        set
        {
            Book.LockCells(value);
            Read();
        }
    }

    /// <summary>On a protected sheet only the result is to be seen.</summary>
    public bool HidesFormula
    {
        get => Book.Look.HidesFormula;
        set
        {
            Book.Style(new StyleChange { HidesFormula = value });
            Read();
        }
    }

    public string LockText => Loc.Get(Book.IsProtected ? "Format_LockNow" : "Format_LockHint");

    public override ICommand? DefaultCommand => IsCustom ? ApplyCodeCommand : null;

    private void Read()
    {
        _reading = true;
        _choice = FormatEdit.Read(Book.Look.Format);
        _code = LocalFormat.FromFile(Book.Look.Format, Book.Book.Culture);
        RaiseAll();
        _reading = false;
    }

    public override void PlaceChanged() => Read();

    public override void ContentChanged() => Read();

    private void Apply(FormatChoice choice)
    {
        if (_reading)
        {
            return;
        }
        _choice = choice;
        Book.Style(new StyleChange { Format = FormatEdit.Build(choice) });
        Read();
    }

    public IReadOnlyList<Option<FormatKind>> Kinds => [.. Enum.GetValues<FormatKind>().Select(k => new Option<FormatKind>(k, Loc.Get("Format_" + k)))];

    public Option<FormatKind>? Kind
    {
        get => Kinds.First(k => k.Value == _choice.Kind);
        set
        {
            if (value is null || value.Value == _choice.Kind)
            {
                return;
            }
            var (symbol, decimals) = FormatEdit.Currency(Book.Book.Culture);
            Apply(value.Value switch
            {
                FormatKind.Number => new FormatChoice(FormatKind.Number) { Grouping = true },
                FormatKind.Currency or FormatKind.Accounting => new FormatChoice(value.Value) { Symbol = symbol, Decimals = decimals },
                FormatKind.Percent => new FormatChoice(FormatKind.Percent) { Decimals = 0 },
                FormatKind.Fraction => new FormatChoice(FormatKind.Fraction) { Decimals = 1 },
                FormatKind.Date => new FormatChoice(FormatKind.Date) { Code = FormatEdit.DateCodes[0] },
                FormatKind.Time => new FormatChoice(FormatKind.Time) { Code = FormatEdit.TimeCodes[0] },
                // A custom format begins from the one that is there.
                FormatKind.Custom => new FormatChoice(FormatKind.Custom) { Code = Book.Look.Format },
                _ => new FormatChoice(value.Value),
            });
            if (value.Value == FormatKind.Custom)
            {
                _choice = _choice with { Kind = FormatKind.Custom };
                RaiseAll();
            }
        }
    }

    public bool HasDecimals => _choice.Kind is FormatKind.Number or FormatKind.Currency or FormatKind.Accounting or FormatKind.Percent or FormatKind.Scientific;

    public bool HasGrouping => _choice.Kind == FormatKind.Number;

    public bool HasRed => _choice.Kind is FormatKind.Number or FormatKind.Currency;

    public bool HasSymbol => _choice.Kind is FormatKind.Currency or FormatKind.Accounting;

    public bool HasCodes => _choice.Kind is FormatKind.Date or FormatKind.Time;

    public bool IsCustom => _choice.Kind == FormatKind.Custom;

    public bool IsText => _choice.Kind == FormatKind.Text;

    public int Decimals
    {
        get => _choice.Decimals;
        set => Apply(_choice with { Decimals = Math.Clamp(value, 0, 15) });
    }

    public bool Grouping
    {
        get => _choice.Grouping;
        set => Apply(_choice with { Grouping = value });
    }

    public bool RedNegative
    {
        get => _choice.RedNegative;
        set => Apply(_choice with { RedNegative = value });
    }

    public IReadOnlyList<string> Symbols => FormatEdit.Symbols;

    public string? Symbol
    {
        get => _choice.Symbol;
        set
        {
            if (value is not null && value != _choice.Symbol)
            {
                Apply(_choice with { Symbol = value });
            }
        }
    }

    /// <summary>Dates and times shown as they would look.</summary>
    public IReadOnlyList<Option<string>> Codes
    {
        get
        {
            var sample = Book.Sheet.ValueAt(Book.Place.Active.Row, Book.Place.Active.Col) is { IsNumber: true, Number: >= 1 and < 2_958_466 } v ? v : (CellValue)(Serial.From(2026, 12, 24) ?? 46000) ;
            var codes = _choice.Kind == FormatKind.Time ? FormatEdit.TimeCodes : FormatEdit.DateCodes;
            var all = codes.Contains(_choice.Code) || !HasCodes ? codes : [_choice.Code, .. codes];
            var value = _choice.Kind == FormatKind.Time && sample.Number == Math.Floor(sample.Number) ? (CellValue)(sample.Number + 0.5677) : sample;
            return [.. all.Select(c => new Option<string>(c, NumberFormat.For(c).Format(value, Book.Book.Culture, Book.Book.Date1904).Text))];
        }
    }

    public Option<string>? ChosenCode
    {
        get => Codes.FirstOrDefault(c => c.Value == _choice.Code);
        set
        {
            if (value is not null && value.Value != _choice.Code)
            {
                Apply(_choice with { Code = value.Value });
            }
        }
    }

    private string _code = "";

    /// <summary>The code of a custom format, written the way of the user's language.</summary>
    public string Code
    {
        get => _code;
        set => Set(ref _code, value);
    }

    private void ApplyCode()
    {
        var typed = Code;
        var code = string.IsNullOrWhiteSpace(typed) ? "General" : FormatRules.FromUser(typed, Book.Book.Culture);
        Apply(new FormatChoice(FormatKind.Custom) { Code = code ?? LocalFormat.ToFile(typed, Book.Book.Culture) });
        if (code is null && Book.Look.Format is var stays && LocalFormat.FromFile(stays, Book.Book.Culture) != typed)
        {
            // It was refused: what was typed stays in the field, to be put right.
            (_choice, _code) = (new FormatChoice(FormatKind.Custom) { Code = stays }, typed);
            RaiseAll();
        }
    }

    public string Sample
    {
        get
        {
            var t = Editor.Shown(Book.Sheet, Book.Place.Active.Row, Book.Place.Active.Col);
            return Loc.F("Format_Sample", t.Length > 0 ? t : NumberFormat.For(Book.Look.Format).Format(1234.5, Book.Book.Culture, Book.Book.Date1904).Text);
        }
    }

    public IReadOnlyList<Option<LineStyle>> LineStyles => [.. new[] { LineStyle.Thin, LineStyle.Medium, LineStyle.Thick, LineStyle.Double, LineStyle.Dashed, LineStyle.Dotted }.Select(l => new Option<LineStyle>(l, Loc.Get("Line_" + l)))];

    public Option<LineStyle>? Line
    {
        get => LineStyles.First(l => l.Value == _line);
        set
        {
            if (value is not null)
            {
                Set(ref _line, value.Value);
            }
        }
    }

    public Brush LineColor => _lineColor < 0 ? Appearance.Brush("MxSheetTextBrush") : new SolidColorBrush(CellPainter.ToColor(new Rgb(_lineColor)));
}

/// <summary>The colours offered for texts, backgrounds, lines and tabs.</summary>
public static class Swatches
{
    /// <summary>Shades of ten colours, from pale to dark, each with the keys of its name.</summary>
    public static IReadOnlyList<(int Value, string Shade, string Name)> All { get; } =
    [
        (0xFFFFFF, "", "White"), (0xFCE4E4, "Pale", "Red"), (0xFFE9D6, "Pale", "Orange"), (0xFFF6CC, "Pale", "Yellow"), (0xE2F3DC, "Pale", "Green"), (0xD6F0F1, "Pale", "Teal"), (0xDCE9FA, "Pale", "Blue"), (0xEADFF5, "Pale", "Purple"), (0xFBE0EE, "Pale", "Pink"), (0xEFE5DC, "Pale", "Brown"),
        (0xD0D3D6, "Light", "Gray"), (0xF2A3A3, "Light", "Red"), (0xFFC08A, "Light", "Orange"), (0xFFE27A, "Light", "Yellow"), (0xA9D99A, "Light", "Green"), (0x8FD6D9, "Light", "Teal"), (0x9CC2F2, "Light", "Blue"), (0xC6A8E3, "Light", "Purple"), (0xF3A6CC, "Light", "Pink"), (0xCFB59F, "Light", "Brown"),
        (0x7F868C, "", "Gray"), (0xD92525, "", "Red"), (0xEF7A1A, "", "Orange"), (0xFFC800, "", "Yellow"), (0x3C9A35, "", "Green"), (0x12939A, "", "Teal"), (0x1F6FD6, "", "Blue"), (0x7E42B8, "", "Purple"), (0xD6377F, "", "Pink"), (0x8B5E3C, "", "Brown"),
        (0x000000, "", "Black"), (0x8E1010, "Dark", "Red"), (0xA94E06, "Dark", "Orange"), (0x8A6A00, "Dark", "Yellow"), (0x1F5F1B, "Dark", "Green"), (0x0A585D, "Dark", "Teal"), (0x123F80, "Dark", "Blue"), (0x4C2374, "Dark", "Purple"), (0x8C1B50, "Dark", "Pink"), (0x513420, "Dark", "Brown"),
    ];

    /// <summary>What a colour is called: the name of the most similar one here.</summary>
    public static string Nearest(Rgb color)
    {
        // Eyes tell greens apart best and blues worst.
        static double Far(Rgb a, Rgb b) => (2.0 * (a.R - b.R) * (a.R - b.R)) + (4.0 * (a.G - b.G) * (a.G - b.G)) + (3.0 * (a.B - b.B) * (a.B - b.B));
        static bool IsGray(Rgb c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) < 20;
        return NameOf(All.Where(c => IsGray(new Rgb(c.Value)) == IsGray(color)).MinBy(c => Far(color, new Rgb(c.Value))));
    }

    public static string NameOf((int Value, string Shade, string Name) c) => c.Shade.Length == 0 ? Loc.Get("Color_" + c.Name) : Loc.F("Shade_" + c.Shade, Loc.Get("Color_" + c.Name));
}
