// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Matrix.Common.Editing;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;
using Drawing = Matrix.Sheets.Files.Drawing;
using Matrix.Sheets.Vba;

namespace Matrix.Sheets.UI;

/// <summary>A drawing ready to be shown; without a picture or a chart that can be drawn only its place and name are.</summary>
public sealed record PictureInfo(Drawing Drawing, ImageSource? Image, ChartInfo? Chart = null)
{
    /// <summary>The slicer or the timeline whose window it is.</summary>
    public SlicerView? Slicer { get; init; }

    /// <summary>The shape, or the diagram of shapes, that can be drawn.</summary>
    public ShapeInfo? Shape { get; init; }

    /// <summary>It starts something when it is pressed: a recording of this program, or a macro of Excel.</summary>
    public bool IsButton => Drawing.Button is not null || Drawing.Macro is not null;

    /// <summary>The shape has a filling or an edge. One with a macro and nothing but words on the bare sheet is drawn as a button: nobody would know that it can be pressed.</summary>
    public bool IsSeen => Shape is { } s && s.Part.In(new ShapeBox(0, 0, 100, 100)).Any(p => p.Part.Fill is not null || p.Part.Line is not null);

    /// <summary>What stands on it, when it is drawn as a button.</summary>
    public string ButtonText => Drawing.Button is { } b ? b.Text : Drawing.MacroText.Length > 0 ? Drawing.MacroText : Name;

    public string Name => Drawing.Name;

    public DrawingKind Kind => Drawing.Kind;

    /// <summary>A shape, a line or a group whose looks can be changed here.</summary>
    public bool IsShape => Kind == DrawingKind.Shape && Drawing is { CanChange: true, Button: null } && Shape is not null;

    /// <summary>It was made of a list of words here.</summary>
    public bool IsDiagram => Kind == DrawingKind.Shape && Editor.IsDiagram(Drawing);

    /// <summary>A diagram Excel has made of words: it is shown, and stays as it is.</summary>
    public bool IsSmartArt => Kind == DrawingKind.Other && Shape is not null;

    /// <summary>What a line is tied to at its two ends, in words; empty for a loose end.</summary>
    public (string Begin, string End) Ties { get; init; } = ("", "");

    /// <summary>It can have words of its own.</summary>
    public bool HasWords => IsShape && Shape!.Part is { Children: null, IsLine: false };

    /// <summary>How far it is turned, in degrees.</summary>
    public double Turn => Shape?.Part.Turn is { } t ? ((t % 360) + 360) % 360 : 0;

    public (bool X, bool Y) Flips => Shape is { } s ? (s.Part.FlipX, s.Part.FlipY) : (false, false);

    public bool CanTurn => Drawing.CanChange && Drawing.Button is null && (IsShape || Kind == DrawingKind.Picture);

    /// <summary>What it is called in lists: a chart by its title, which says more than "Chart 3".</summary>
    public string Label => Chart?.Name is { Length: > 0 } title ? title : Slicer is not null ? Slicer.Slicer.Caption : IsButton && ButtonText.Length > 0 ? ButtonText : (Kind == DrawingKind.Shape || IsSmartArt) && Shape?.Words is { Length: > 0 } words ? words.Length > 60 ? words[..60] + "…" : words
        : Ties is not ("", "") ? Loc.F(Ties.Begin.Length == 0 || Ties.End.Length == 0 ? "Shape_TiedTo" : "Shape_Between", Ties.Begin.Length > 0 ? Ties.Begin : Ties.End, Ties.End) : Kind == DrawingKind.Shape && Drawing.Description.Length > 0 ? Drawing.Description.Length > 60 ? Drawing.Description[..60] + "…" : Drawing.Description : Name.Length > 0 && !IsDiagram ? Name : KindText;

    /// <summary>"Picture", "chart"…</summary>
    public string KindText => Loc.Get("Grid_Kind_" + (IsButton ? "Button" : IsDiagram ? "Words" : IsSmartArt ? "SmartArt" : IsShape && Shape!.Part.IsLine ? "Line" : IsShape && Shape!.Part.Children is not null ? "Group" : Slicer is { Slicer.IsTimeline: true } ? "Timeline" : Kind.ToString()));
}

/// <summary>A tab at the bottom of the window.</summary>
public sealed record SheetTab(Sheet Sheet, bool IsCurrent, Brush? Color, bool IsLocked, bool IsTogether)
{
    public string Name => Sheet.Name;

    /// <summary>It is together with the one in front, which has a colour of its own.</summary>
    public bool IsWithIt => IsTogether && !IsCurrent;

    /// <summary>For screen readers, which do not see the mark.</summary>
    public string Spoken => IsTogether ? Loc.F("Tabs_Together", Sheet.Name) : Sheet.Name;
}

/// <summary>An open workbook: where the user is in it, and everything the buttons and keys do.</summary>
public sealed partial class WorkbookViewModel : ObservableObject, IDocument
{
    private readonly Dictionary<Sheet, SheetPlace> _places = [];
    private readonly Dictionary<Sheet, (OoxmlPackage? Package, List<PictureInfo> List)> _pictures = [];
    private readonly DispatcherTimer _sumTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _panelTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private WorkbookView? _view;
    private Sheet _sheet;
    private string? _problem;
    private string? _notice;
    private PanelViewModel? _panel;
    private string _sums = "";

    public WorkbookViewModel(ShellViewModel shell, SheetsModule module, Workbook book, string? path)
    {
        Shell = shell;
        RelayCommand.MadeFor(shell);
        SheetsModule = module;
        Book = book;
        Editor = new Editor(book);
        Editor.Said += (key, args) => Shell.ShowToast(Loc.F(key, args));
        OpenedFrom = path;
        book.HomeFolder ??= path is not null && Path.IsPathRooted(path) ? Path.GetDirectoryName(path) : null;
        _sheet = (book.ActiveSheet is { State: SheetState.Visible } a ? a : null) ?? book.Sheets.FirstOrDefault(s => s.State == SheetState.Visible) ?? book.Sheets[0];
        Place = PlaceOf(_sheet);
        MakeCommands();
        MakeListCommands();
        MakePivotCommands();
        MakeLookCommands();
        MakeSlicerCommands();
        Editor.Layout = new ScreenLayout(() => ShellViewModel.IsAside ? _texts! : SheetView.Grid.Texts);
        MakeMacroCommands();
        MakeTogetherCommands();
        MakeCheckingCommands();
        MakeViewCommands();
        book.Changed += OnBookChanged;
        book.RuleTimes.GivenUp += OnRuleGivenUp;
        Loc.Instance.PropertyChanged += OnLanguage;
        _sumTimer.Tick += (_, _) =>
        {
            if (Shell.IsBusy)
            {
                // It ticks again.
                return;
            }
            _sumTimer.Stop();
            SumUp();
        };
        book.History.Changing += EndSum;
        _panelTimer.Tick += (_, _) =>
        {
            if (Shell.IsBusy || !MayGoAside && Book.IsLarge)
            {
                // A panel may have to look through the whole list again; that can wait.
                return;
            }
            _panelTimer.Stop();
            Panel?.ContentChanged();
            CheckPivots();
        };
        _notice = path is null ? null : NoticeText();
        RefreshTabs();
        ReadLook();
        TellView();
        CheckPivots();
    }

    public ShellViewModel Shell { get; }

    public SheetsModule SheetsModule { get; }

    public Workbook Book { get; }

    public Editor Editor { get; }

    /// <summary>The file the workbook was read from.</summary>
    public string? OpenedFrom { get; }

    /// <summary>The cells or their look are different.</summary>
    public event Action? ContentChanged;

    /// <summary>The selection is different.</summary>
    public event Action? PlaceChanged;

    public event Action? SheetSwitched;

    /// <summary>The sheet has to scroll to the active cell.</summary>
    public event Action? Reveal;

    // ---- Sheets ----

    public Sheet Sheet => _sheet;

    public SheetPlace Place { get; private set; }

    public ObservableCollection<SheetTab> Tabs { get; } = [];

    /// <summary>What is selected on a sheet, also when another one is in front.</summary>
    internal SheetPlace PlaceOf(Sheet sheet)
    {
        if (!_places.TryGetValue(sheet, out var place))
        {
            _places[sheet] = place = new SheetPlace(sheet);
            place.Changed += () =>
            {
                if (place == Place)
                {
                    OnPlaceChanged();
                }
            };
        }
        return place;
    }

    public void Show(Sheet sheet)
    {
        if (sheet == _sheet || !Book.Sheets.Contains(sheet))
        {
            return;
        }
        // Among sheets that are together the same cells stay selected; whoever goes to another one is done with them. While a formula is typed, one only points at cells there.
        var (from, leaves) = (Place, IsTogether && !Editor.Together.Contains(sheet) && _view?.Grid.Editor.Session is null);
        var follows = IsTogether && Editor.Together.Contains(_sheet) && Editor.Together.Contains(sheet);
        _sheet = sheet;
        Place = PlaceOf(sheet);
        if (follows)
        {
            Place.Follow(from);
        }
        ChoosePicture(null);
        if (leaves)
        {
            Leave();
        }
        RefreshTabs();
        SheetSwitched?.Invoke();
        OnPlaceChanged();
        TellView();
        Raise(nameof(IsWorksheet));
        Raise(nameof(SheetChart));
        Raise(nameof(SheetNotice));
        Panel?.SheetChanged();
        CheckPivots();
    }

    public bool IsWorksheet => _sheet.IsWorksheet;

    /// <summary>The chart a sheet without cells consists of; null for other sheets, and for kinds of charts that cannot be drawn.</summary>
    public ChartInfo? SheetChart => _sheet.IsWorksheet ? null : PicturesOf(_sheet).FirstOrDefault(p => p.Chart is not null)?.Chart;

    /// <summary>Said in place of the cells for sheets this program cannot show.</summary>
    public string? SheetNotice => _sheet.IsWorksheet || SheetChart is not null ? null : Loc.F("Sheet_NotShown", _sheet.Name);

    public void NextSheet(int by)
    {
        // A macro that starts because of the last entry finds the sheet in front on which it was made.
        if (!FinishTyping() || !IsSettled(() => NextSheet(by)))
        {
            return;
        }
        var visible = Book.Sheets.Where(s => s.State == SheetState.Visible).ToList();
        var i = visible.IndexOf(_sheet) + by;
        if (i >= 0 && i < visible.Count)
        {
            Show(visible[i]);
        }
    }

    private void RefreshTabs()
    {
        var now = Book.Sheets.Where(s => s.State == SheetState.Visible || s == _sheet).Select(s => new SheetTab(s, s == _sheet, Book.Styles.Colors.Read(s.TabColor) is { } c ? new SolidColorBrush(CellPainter.ToColor(c)) : null, s.IsProtected, Editor.Together.Contains(s))).ToList();
        if (Tabs.Count == now.Count && Tabs.Zip(now).All(x => x.First.Sheet == x.Second.Sheet && x.First.IsCurrent == x.Second.IsCurrent && x.First.IsLocked == x.Second.IsLocked && x.First.IsTogether == x.Second.IsTogether && _tabNames.GetValueOrDefault(x.First.Sheet) == x.Second.Name && x.First.Color?.ToString() == x.Second.Color?.ToString()))
        {
            return;
        }
        Tabs.Clear();
        _tabNames.Clear();
        foreach (var t in now)
        {
            Tabs.Add(t);
            _tabNames[t.Sheet] = t.Name;
        }
        TabsChanged?.Invoke();
    }

    private readonly Dictionary<Sheet, string> _tabNames = [];

    public event Action? TabsChanged;

    // ---- When something changes ----

    private bool _isTellingRule;

    /// <summary>A rule takes too long. That comes out in the middle of drawing: it is told, and everything drawn without its colours, when that is over.</summary>
    private void OnRuleGivenUp()
    {
        if (_isTellingRule)
        {
            return;
        }
        _isTellingRule = true;
        System.Windows.Application.Current.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => Shell.WhenBack(() =>
        {
            _isTellingRule = false;
            if (!_isClosed)
            {
                Shell.ShowToast(Loc.Get("Rules_GivenUp"));
                ContentChanged?.Invoke();
            }
        }));
    }

    private void OnBookChanged()
    {
        if (_isPlaying || ShellViewModel.IsAside)
        {
            _changedMeanwhile = true;
            return;
        }
        ShowChanges();
    }

    private void ShowChanges()
    {
        if (!Book.Sheets.Contains(_sheet) || _sheet.State != SheetState.Visible)
        {
            var i = Math.Clamp(_lastIndex, 0, Book.Sheets.Count - 1);
            Show(Book.Sheets.Skip(i).Concat(Book.Sheets.Take(i).Reverse()).FirstOrDefault(s => s.State == SheetState.Visible) ?? Book.Sheets[0]);
        }
        _lastIndex = Book.Sheets.IndexOf(_sheet);
        // A step that was called off, or refused half way, has been taken back: then nothing has changed, and what was cut is still waiting.
        var isOther = Book.History.Position != _shownPosition;
        _shownPosition = Book.History.Position;
        if (_copied is { } clip && (clip.Sheet.Book != Book || !Book.Sheets.Contains(clip.Sheet) || isOther && !_keepCopy))
        {
            ForgetCopy();
        }
        if (isOther)
        {
            FollowShared();
        }
        if (_chosen is not null && ChosenPicture is null)
        {
            ChoosePicture(null, gone: true);
        }
        if (_trial is not null && !IsTrial)
        {
            ForgetTrial();
        }
        if (Editor.KeepTogether())
        {
            ShowTogether();
        }
        ForgetText();
        RefreshTabs();
        // The way of looking at the sheet may have been undone.
        TellView();
        ContentChanged?.Invoke();
        Place.Refresh();
        _panelTimer.Stop();
        _panelTimer.Start();
    }

    private int _lastIndex;

    /// <summary>The state of the workbook that was shown last.</summary>
    private long _shownPosition;

    private void OnPlaceChanged()
    {
        // Whoever goes on to other cells has done with the picture: keys such as Delete are for the cells again.
        if (_chosen is not null && Place.Area != _chosenAt)
        {
            ChoosePicture(null);
        }
        ReadLook();
        TellTogether();
        PlaceChanged?.Invoke();
        Raise(nameof(PlaceName));
        Raise(nameof(BarText));
        _sumTimer.Stop();
        _sumTimer.Start();
        Panel?.PlaceChanged();
    }

    private void OnLanguage(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != "Item[]")
        {
            return;
        }
        if (Shell.IsAway)
        {
            Shell.WhenBack(() => OnLanguage(sender, e));
            return;
        }
        Book.Culture = Loc.Instance.Texts.Culture;
        _notice = _notice is null ? null : NoticeText();
        WordsNotice = _missingWords is { } missing && WordsNotice is not null ? MissingText(missing) : null;
        ContentChanged?.Invoke();
        OnPlaceChanged();
        ShowTogether();
        RaiseAll();
        Panel?.LanguageChanged();
    }

    // ---- Zoom ----

    public double Zoom
    {
        get => Place.Zoom;
        set
        {
            var v = double.IsFinite(value) ? Math.Clamp(value, 0.3, 4) : 1;
            if (Math.Abs(v - Place.Zoom) > 0.001)
            {
                Place.Zoom = v;
                Raise();
                Raise(nameof(ZoomText));
                ContentChanged?.Invoke();
                Reveal?.Invoke();
            }
        }
    }

    public string ZoomText => Loc.F("Settings_TextSizeValue", Math.Round(Zoom * 100));

    // ---- Where the user is, in words ----

    /// <summary>The address (or name) of the selection.</summary>
    public string PlaceName
    {
        get
        {
            if (!IsWorksheet)
            {
                return "";
            }
            var a = Place.Area;
            var text = Printer.SheetPrefix(new SheetSpec(_sheet.Name)) + A1.AbsRange(a);
            return Book.Names.FirstOrDefault(n => !n.IsBuiltIn && !n.IsHidden && n.Text == text)?.Name ?? (_sheet.MergeAt(Place.Active.Row, Place.Active.Col) == a ? Place.Active.ToString() : A1.Range(a));
        }
    }

    /// <summary>What the bar shows for the active cell.</summary>
    public string BarText => IsWorksheet ? Editor.EditText(_sheet, Place.Active.Row, Place.Active.Col) : "";

    /// <summary>For screen readers.</summary>
    public string SpokenPlace
    {
        get
        {
            if (!IsWorksheet)
            {
                return _sheet.Name;
            }
            var (row, col) = (Place.Active.Row, Place.Active.Col);
            var text = SpokenCell(row, col);
            return IsAreaSelected ? $"{text}, {Loc.F("Cell_Selected", PlaceName)}" : text;
        }
    }

    /// <summary>More than one cell is selected; those merged into one count as one.</summary>
    public bool IsAreaSelected => IsWorksheet && Place.Area.Count > 1 && Place.Area != _sheet.MergeAt(Place.Active.Row, Place.Active.Col);

    /// <summary>What a cell shows, as text.</summary>
    public string ShownIn(int row, int col) => CellPainter.TextOf(_sheet, row, col, _sheet.LookAt(row, col), 255).Text;

    /// <summary>A cell in words: where it is, what it shows, and what else there is to know about it.</summary>
    public string SpokenCell(int row, int col)
    {
        var shown = _sheet.BoxAt(row, col) is { } ticked ? Loc.Get(ticked ? "Cell_BoxOn" : "Cell_BoxOff") : ShownIn(row, col);
        var text = $"{A1.Cell(row, col)}: {(shown.Length > 0 ? shown : Loc.Get("Cell_Empty"))}";
        if (_sheet.Cells.Get(row, col)?.Formula is not null)
        {
            text += ", " + (Editor.IsFormulaHidden(_sheet, row, col) ? Loc.Get("Cell_FormulaHidden") : Loc.F("Cell_Formula", Editor.EditText(_sheet, row, col)));
        }
        if (SuspectAt(row, col) is { } suspect)
        {
            text += ", " + Loc.F("Suspect_Spoken", SuspectWords.Title(suspect));
        }
        if (SpokenWords(row, col) is { Length: > 0 } words)
        {
            text += ", " + words;
        }
        if (SpokenSpark(row, col) is { Length: > 0 } spark)
        {
            text += ", " + spark;
        }
        if (Matrix.Sheets.Editing.Editor.FilterAt(_sheet, row, col) is not null)
        {
            text += ", " + Loc.Get("Cell_Filter");
        }
        if (PivotFoldAt(row, col) is { } group)
        {
            text += ", " + Loc.Get(group.Folded ? "Cell_PivotFolded" : "Cell_PivotOpen");
        }
        if (_sheet.Checks.At(row, col) is { } check)
        {
            text += string.Concat(((string[])[check.HasArrow ? Loc.Get("Cell_Choices") : "", check.PromptTitle, check.Prompt]).Where(t => t.Length > 0).Select(t => ", " + t));
        }
        if (_sheet.Notes.At(row, col) is { } note)
        {
            text += ", " + Loc.F("Cell_Note", note.AllText);
        }
        if (Editor.LinkAt(_sheet, new CellPos(row, col)) is { } link)
        {
            text += ", " + Loc.F("Cell_Link", LinkTarget.Readable(link.Target, 200));
        }
        return text;
    }

    /// <summary>Goes to an address or name typed by the user; a new word names the selection.</summary>
    public void GoTo(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || !FinishTyping() || !IsSettled(() => GoTo(text)))
        {
            return;
        }
        var sheet = _sheet;
        var rest = text;
        if (text.LastIndexOf('!') is > 0 and var mark)
        {
            var name = text[..mark].Trim('\'').Replace("''", "'");
            if (Book.FindSheet(name) is not { IsWorksheet: true } other)
            {
                Shell.ShowToast(Loc.F("Go_NoSheet", name));
                return;
            }
            sheet = other;
            rest = text[(mark + 1)..];
        }
        if (A1.TryRange(rest.ToUpperInvariant(), out var area))
        {
            GoTo(sheet, area);
            return;
        }
        // A name that is there is never given to other cells from here, whatever it stands for and wherever it applies.
        if ((Book.FindName(rest, sheet) ?? Book.Names.FirstOrDefault(n => !n.IsBuiltIn && string.Equals(n.Name, text, StringComparison.OrdinalIgnoreCase))) is { } known)
        {
            GoTo(known);
            return;
        }
        if (Book.FindTable(text) is { } table)
        {
            GoTo(table.Sheet, table.DataArea);
            return;
        }
        if (!Editor.IsValidName(text))
        {
            Shell.ShowToast(Loc.F("Go_Unknown", text));
            return;
        }
        Do(() =>
        {
            Editor.DefineName(text, _sheet, Place.Area);
            Shell.ShowToast(Loc.F("Go_Named", text));
        });
    }

    /// <summary>Goes to the cells a name stands for; it may also stand for a number or a formula.</summary>
    public void GoTo(DefinedName name)
    {
        if (!FinishTyping() || !IsSettled(() => GoTo(name)))
        {
            return;
        }
        if (name.Tree is AreaNode a && a.At(0, 0) is { } area && (a.Sheet is null ? name.Scope ?? _sheet : Book.FindSheet(a.Sheet.Name)) is { } sheet)
        {
            GoTo(sheet, area);
        }
        else
        {
            Shell.ShowToast(Loc.F("Go_NoCells", name.Name));
        }
    }

    public void GoTo(Sheet sheet, Area area)
    {
        if (sheet.State != SheetState.Visible)
        {
            Shell.ShowToast(Loc.F("Go_Hidden", sheet.Name));
            return;
        }
        Show(sheet);
        if (sheet.IsWorksheet)
        {
            Place.Select(area);
            Reveal?.Invoke();
        }
    }

    // ---- Sum of the selection ----

    public string Sums
    {
        get => _sums;
        private set => Set(ref _sums, value);
    }

    /// <summary>So many cells are added up before anybody could notice.</summary>
    private const long SummedAtOnce = 200_000;

    /// <summary>A sum of millions of cells that is being worked out on the side.</summary>
    private sealed class SumWork
    {
        public readonly CancellationTokenSource Stop = new();
        public Task<string> All = Task.FromResult("");
    }

    private SumWork? _summing;

    /// <summary>Adds up what is selected. A large selection is gone through on the side, while the user goes on looking around; whatever changes the workbook ends that first.</summary>
    private void SumUp()
    {
        EndSum();
        if (!IsWorksheet || Place.Areas.Count == 1 && Place.Area.IsSingle)
        {
            Sums = "";
            return;
        }
        var (sheet, used) = (_sheet, _sheet.UsedArea);
        List<Area> areas = [.. Place.Areas];
        if (areas.Sum(a => a.Intersect(used)?.Count ?? 0) <= SummedAtOnce)
        {
            Sums = SumsOf(sheet, areas, default);
            return;
        }
        // The old one would be taken for the new one.
        Sums = "";
        var work = new SumWork();
        work.All = Task.Run(() => SumsOf(sheet, areas, work.Stop.Token));
        _summing = work;
        ShellHost.Watch(TakeSumAsync(work));
    }

    private async Task TakeSumAsync(SumWork work)
    {
        try
        {
            var sums = await work.All;
            if (_summing == work)
            {
                _summing = null;
                Sums = sums;
            }
        }
        catch (OperationCanceledException)
        {
            // Something else is selected, or about to change.
        }
    }

    /// <summary>Nobody reads the workbook for a sum any more when this returns. It is called on whichever thread is about to change it.</summary>
    private void EndSum()
    {
        if (Interlocked.Exchange(ref _summing, null) is { } work)
        {
            work.Stop.Cancel();
            Task.WaitAny(work.All);
        }
    }

    private string SumsOf(Sheet sheet, IReadOnlyList<Area> areas, CancellationToken stop)
    {
        double sum = 0;
        long numbers = 0, filled = 0;
        var seen = areas.Count > 1 ? new HashSet<long>() : null;
        string? format = null;
        foreach (var a in areas)
        {
            var hiddenRow = -1;
            var hidden = false;
            foreach (var (row, col, v) in Book.Calculator.ValuesIn(sheet, a))
            {
                if (row != hiddenRow)
                {
                    hiddenRow = row;
                    hidden = sheet.Cells.Props(row).Hidden;
                    stop.ThrowIfCancellationRequested();
                }
                if (hidden || v.IsEmpty || seen?.Add(((long)row << 14) | (uint)col) == false)
                {
                    continue;
                }
                filled++;
                if (v.IsNumber)
                {
                    sum += v.Number;
                    numbers++;
                    format ??= Book.Styles[sheet.StyleAt(row, col)].Format;
                }
            }
        }
        if (filled == 0)
        {
            return "";
        }
        string Text(double x)
        {
            var f = Formats.NumberFormat.For(format ?? "General");
            // Fifteen digits hide the crumbs that adding binary fractions leaves.
            var y = Math.Round(x, 12) is var r && Math.Abs(x) < 1e9 ? r : x;
            return f.IsDate || f.IsText || f.IsGeneral ? y.ToString("#,##0.##########", Book.Culture) : f.Format(y, Book.Culture).Text.Trim();
        }
        return numbers == 0 ? Loc.F("Status_Count", filled) : Loc.F("Status_Sums", Text(sum), Text(sum / numbers), filled);
    }

    // ---- Messages ----

    /// <summary>What is wrong with the formula being typed.</summary>
    public string? Problem
    {
        get => _problem;
        set => Set(ref _problem, value);
    }

    /// <summary>What the user should know about the file that has just been opened.</summary>
    public string? Notice
    {
        get => _notice;
        private set
        {
            if (Set(ref _notice, value))
            {
                Raise(nameof(HasVbaNotice));
                Raise(nameof(HasStartsNotice));
                Raise(nameof(HasOthersNotice));
                Raise(nameof(IsAlarm));
            }
        }
    }

    public ICommand CloseNoticeCommand { get; private set; } = null!;

    private string? NoticeText()
    {
        if (_text is { IsNew: false } && CanReadAgain)
        {
            return TextNotice();
        }
        // Excel leaves an empty project behind where there were macros once.
        var kept = Book.Notices.Where(n => n is not ("strict" or "signature" or "externalLinks") && (n != "macros" || HasVba)).Select(n => Loc.Get("Notice_" + n)).Distinct().ToList();
        var parts = new List<string>();
        if (Vba?.Verdict == VbaVerdict.Alarm)
        {
            parts.Add(Loc.Get("Vba_NoticeAlarm"));
        }
        if (SelfStarts?.CanRun == true)
        {
            parts.Add(Loc.Get(AreStartsOn ? "VbaSelf_NoticeOn" : "VbaSelf_Notice"));
        }
        if (Book.IsOld)
        {
            parts.Add(SourceNotice());
            if (Book.Lost.Count > 0)
            {
                parts.Add(Loc.F("Notice_OldLost", LostText()));
            }
        }
        if (kept.Count > 0)
        {
            parts.Add(Loc.F("Notice_Kept", string.Join(", ", kept)));
        }
        if (HasOthers)
        {
            parts.Add(Loc.Get("Notice_others"));
        }
        if (Book.Notices.Contains("strict"))
        {
            parts.Add(Loc.Get("Notice_strict"));
        }
        if (Book.Notices.Contains("signature"))
        {
            parts.Add(Loc.Get("Notice_signature"));
        }
        if (Book.Calculator.CountOfUncalculated is > 0 and var n)
        {
            parts.Add(Loc.F("Notice_Uncalculated", n));
        }
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    /// <summary>What kind of file it was, and that it stays as it is.</summary>
    private string SourceNotice() => Loc.Get("Notice_" + (Book.Source is BookSource.Web or BookSource.Text && !IsNamedSo ? Book.Source + "Named" : Book.Source.ToString()));

    /// <summary>The file is called what it is: a web page .htm, a text .txt.</summary>
    private bool IsNamedSo => OpenedFrom is null || (Book.Source == BookSource.Text ? SheetsModule.IsText(OpenedFrom) : Path.GetExtension(OpenedFrom).ToLowerInvariant() is ".htm" or ".html" or ".mht" or ".mhtml");

    /// <summary>The same for what can be read in another way: a text file, or the table of a web page.</summary>
    private string TextNotice() => Book.Source == BookSource.Text && IsNamedSo ? Loc.Get("Import_Opened")
        : string.Join(" ", ((string?[])[SourceNotice(), Loc.Get("Import_Look"), Book.Lost.Count > 0 ? Loc.F("Notice_OldLost", LostText()) : null]).OfType<string>());

    internal void Refuse(EditRefusedException e) => Shell.ShowToast(Said(e));

    /// <summary>
    /// Carries out an edit: what is being typed is entered first, and a refusal is explained. In a large workbook it is done on another thread, so it must not touch
    /// the window; for what it has to show there is <see cref="OnScreen"/>.
    /// </summary>
    /// <param name="action">The edit.</param>
    /// <param name="here">It cannot do without the window or the clipboard: it is done on this thread, however long that takes.</param>
    /// <param name="canStop">It is one step, and nothing else is changed by it: it can be called off.</param>
    /// <param name="cells">So many cells are about to be written.</param>
    /// <returns>False when it was refused or called off; nothing has changed then.</returns>
    public bool Do(Action action, bool here = false, bool canStop = true, long cells = 0)
    {
        if (ShellViewModel.IsAside)
        {
            // A part of another one.
            action();
            return true;
        }
        if (Shell.IsBusy || _isPlaying || _isOff || !FinishTyping() || !IsSettledForEdit())
        {
            return false;
        }
        var before = Mouse.OverrideCursor;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            var position = Book.History.Position;
            _ = Editor.TakeStood();
            if (here)
            {
                Hurried(() =>
                {
                    action();
                    return true;
                });
                GoOnWithFormulas();
            }
            else
            {
                Work(() =>
                {
                    action();
                    return true;
                }, null, canStop, cells);
            }
            if (Book.History.Position != position)
            {
                GrowColumns(Place.Areas);
                GrowOthers(Place.Areas);
            }
            return true;
        }
        catch (EditRefusedException e)
        {
            Refuse(e);
            return false;
        }
        catch (CalledOffException)
        {
            Shell.ShowToast(Loc.Get("Busy_CalledOff"));
            return false;
        }
        finally
        {
            Mouse.OverrideCursor = before;
        }
    }

    /// <summary>For an edit that has something to show: at once, or as soon as the thread that does it is through.</summary>
    private void OnScreen(Action act) => Shell.OnScreen(act);

    /// <summary>The same for an edit of the table the active cell is in: all its columns become wide enough.</summary>
    internal bool DoInTable(Action action)
    {
        var position = Book.History.Position;
        if (!Do(action))
        {
            return false;
        }
        if (Book.History.Position != position && CurrentTable is { } t)
        {
            // The totals first: they are the longest numbers.
            GrowColumns([t.Area with { Row1 = t.Area.Row2 }, t.Area], t);
        }
        return true;
    }

    /// <summary>The cells whose numbers may have become longer when something was typed into one.</summary>
    private IReadOnlyList<Area> Touched(int row, int col)
    {
        if (Book.TableAt(_sheet, row, col) is not { } t)
        {
            return [Area.Of(row, col)];
        }
        // Its own formulas follow, and so do the totals; a formula has filled the whole column.
        var areas = new List<Area> { t.Area with { Row1 = row, Row2 = row }, t.Area with { Row1 = t.Area.Row2 } };
        if (_sheet.Cells.Get(row, col)?.Formula is not null)
        {
            areas.Add(t.Area with { Col1 = col, Col2 = col });
        }
        return areas;
    }

    /// <summary>What has just come into a cell of the sheet in front is to fit into its column.</summary>
    internal void Widen(Sheet sheet, CellPos at)
    {
        if (sheet == _sheet)
        {
            GrowColumns([Area.Of(at.Row, at.Col)]);
        }
    }

    /// <summary>
    /// A number that has just come into these cells and does not fit makes its column wider, as part of the same step.
    /// Columns whose width the user has set stay as they are.
    /// </summary>
    /// <param name="areas">The cells that are looked at.</param>
    /// <param name="header">The names in the header of a table have to fit, too, beside their buttons.</param>
    private void GrowColumns(IReadOnlyList<Area> areas, TableInfo? header = null)
    {
        if (_view is null || !_sheet.IsWorksheet || !Book.History.CanUndo)
        {
            return;
        }
        var wider = WiderOn(_sheet, _view.Grid.Metrics, areas, header);
        if (wider.Count > 0)
        {
            Book.History.Extend(() => Editor.WithinTogether(() =>
            {
                foreach (var (c, w) in wider)
                {
                    Editor.SetWidth(_sheet, c, c, w, custom: false);
                }
            }));
        }
    }

    /// <summary>The columns of a sheet that are too narrow for the numbers in these cells, and how wide they have to be.</summary>
    private static Dictionary<int, double> WiderOn(Sheet sheet, Metrics metrics, IReadOnlyList<Area> areas, TableInfo? header)
    {
        var wider = new Dictionary<int, double>();
        var most = 2000;
        bool MayGrow(int c) => sheet.ColumnAt(c) is not ({ CustomWidth: true } or { Hidden: true });
        if (header is { HeaderRows: > 0, Filter: not null })
        {
            for (var c = header.Area.Col1; c <= Math.Min(header.Area.Col2, header.Area.Col1 + 300); c++)
            {
                if (MayGrow(c) && metrics.WidthForHeader(header.Area.Row1, c) is { } w)
                {
                    wider[c] = w;
                }
            }
        }
        foreach (var a in areas)
        {
            if (a.Intersect(sheet.UsedArea) is not { } used)
            {
                continue;
            }
            for (var c = used.Col1; c <= used.Col2 && most > 0; c++)
            {
                if (MayGrow(c) && metrics.WidthForNumbers(c, used.Row1, used.Row2, ref most) is { } w)
                {
                    wider[c] = Math.Max(w, wider.GetValueOrDefault(c));
                }
            }
        }
        return wider;
    }

    // ---- Typing ----

    public bool FinishTyping()
    {
        if (Shell.IsAway)
        {
            // Nothing is entered into a workbook that is being changed, and nothing else is begun.
            return false;
        }
        if (_view?.Grid.Editor.Finish() == false)
        {
            return false;
        }
        Panel?.Commit();
        _macroPage?.Keep();
        return FinishForm();
    }

    /// <summary>Whether something can be typed into the active cell; says why when not.</summary>
    public bool MayType()
    {
        if (IsOutOfSight())
        {
            return false;
        }
        if (Editor.Refusal(_sheet, Area.Of(Place.Active.Row, Place.Active.Col)) is not { Key: not "refused.array" } e)
        {
            return true;
        }
        Refuse(e);
        return false;
    }

    /// <summary>Takes what was typed. When it is a wrong formula, tells what is wrong and where.</summary>
    /// <param name="s">The typing that ends.</param>
    /// <param name="text">What was typed.</param>
    /// <param name="everywhere">It is for all selected cells.</param>
    /// <param name="accept">The checks of the cells do not matter.</param>
    /// <param name="wrongAt">Where the text is wrong; -1 for all of it.</param>
    public bool Enter(EditSession s, string text, bool everywhere, bool accept, out int? wrongAt)
    {
        wrongAt = null;
        if (Shell.IsAway)
        {
            return false;
        }
        // What was in the cell before may stay there.
        accept |= !everywhere && text == s.Before || s.Unchecked == text;
        var together = IsTogether && Editor.Together.Contains(s.Sheet);
        if (together && !everywhere && s.IsOpened && text == s.Before)
        {
            // It was only looked at: that must not write what stands here over what stands on the other sheets.
            Problem = null;
            return true;
        }
        FormulaException? wrong = null;
        // A closing bracket forgotten at the end is put there, as everybody expects.
        foreach (var candidate in (string[])[text, text + ")", text + "))", text + ")))"])
        {
            if (wrong is not null && !Editor.IsFormula(text))
            {
                break;
            }
            try
            {
                // Cells may have been pointed at on another sheet, which is in front then: the selection is that of the cell's own.
                var areas = everywhere ? PlaceOf(s.Sheet).Areas : null;
                // A forgotten bracket makes it no other text.
                if (together && !(s.ForAll is { } all && all.Everywhere == everywhere && all.Text.TrimEnd(')') == text.TrimEnd(')')))
                {
                    Editor.CheckTyped(s.Sheet, s.Row, s.Col, candidate);
                    if ((areas is null ? Editor.OtherContentUnder(s.Sheet, s.Row, s.Col, candidate) : FindOut(() => Editor.OtherContentIn(s.Sheet, areas), ShellViewModel.TypingPatience)) is not { } others)
                    {
                        // Looking has been called off.
                        return false;
                    }
                    if (others.Count > 0)
                    {
                        Problem = null;
                        ShellHost.Watch(AskAboutTypingAsync(s, others, everywhere));
                        return false;
                    }
                }
                Work(() =>
                {
                    Editor.OnEach(s.Sheet, areas is not null ? areas[^1] : Area.Of(s.Row, s.Col), sheet =>
                    {
                        if (areas is not null)
                        {
                            Editor.SetInputs(sheet, areas, new CellPos(s.Row, s.Col), candidate, accept);
                        }
                        else
                        {
                            Editor.SetInput(sheet, s.Row, s.Col, candidate, accept);
                        }
                    });
                    return true;
                }, patience: ShellViewModel.TypingPatience);
                Problem = null;
                if (s.Sheet == _sheet)
                {
                    GrowColumns(everywhere ? Place.Areas : Touched(s.Row, s.Col), !everywhere && Book.TableAt(_sheet, s.Row, s.Col) is { } t && t.Area.Row1 == s.Row ? t : null);
                }
                if (together)
                {
                    GrowOthers(areas ?? [Area.Of(s.Row, s.Col)]);
                }
                AfterTyping(s, candidate, areas);
                return true;
            }
            catch (FormulaException e)
            {
                wrong ??= e;
            }
            catch (EditRefusedException e)
            {
                Problem = Said(e) + " " + Loc.Get("Typing_Escape");
                return false;
            }
            catch (CheckFailedException e)
            {
                return Unsuitable(e, s, candidate, everywhere, out wrongAt);
            }
            catch (CalledOffException)
            {
                // What was typed stays where it was typed.
                Shell.ShowToast(Loc.Get("Busy_CalledOff"));
                return false;
            }
        }
        Problem = Explain(wrong!) + " " + Loc.Get("Typing_Escape");
        wrongAt = wrong!.Function is null && wrong.Key is null ? wrong.Position + 1 : null;
        return false;
    }

    /// <summary>What was typed does not suit the check of its cell: it is refused, asked about, or accepted with a word.</summary>
    private bool Unsuitable(CheckFailedException e, EditSession s, string text, bool everywhere, out int? wrongAt)
    {
        wrongAt = -1;
        var where = e.Sheet != s.Sheet ? e.Sheet.Name + ", " + e.At + ": " : e.At == new CellPos(s.Row, s.Col) ? "" : e.At + ": ";
        var said = where + CheckText.Problem(Editor, e.Sheet, e.Check, e.At, titled: e.Check.Level == CheckLevel.Ask);
        switch (e.Check.Level)
        {
            case CheckLevel.Tell:
                if (!Enter(s, text, everywhere, true, out wrongAt))
                {
                    return false;
                }
                Shell.ShowToast(said);
                return true;
            case CheckLevel.Ask:
                Problem = null;
                ShellHost.Watch(AskAboutAsync(s, e.Check.ProblemTitle, said));
                return false;
            default:
                Problem = said + " " + Loc.Get("Typing_Escape");
                return false;
        }
    }

    /// <summary>Typing goes on, or ends with what was typed, as the user answers.</summary>
    private async Task AskAboutAsync(EditSession s, string title, string text)
    {
        if (_view is not { Grid.Editor: var editor } || Shell.HasDialog)
        {
            return;
        }
        var typed = editor.Typed;
        var keep = await Shell.AskAsync(title.Length > 0 ? title : Loc.Get("Check_AskTitle"), text, [Loc.Get("Check_Keep")], Loc.Get("Check_Correct")) == 0;
        if (editor.Session == s)
        {
            s.Unchecked = keep ? typed : null;
            editor.GoOn(keep);
        }
    }

    /// <summary>Puts one of the choices of a cell into it.</summary>
    public bool Choose(EditSession s, Choice choice)
    {
        if (s.Sheet != _sheet || !IsTogether)
        {
            return Do(() => Editor.Choose(s.Sheet, s.Row, s.Col, choice));
        }
        ReplaceOnEach([Area.Of(s.Row, s.Col)], sheet => Editor.Choose(sheet, s.Row, s.Col, choice), loses: Loses.Contents | Loses.IntoMerges);
        return true;
    }

    /// <summary>The active cell has a list that can be opened.</summary>
    public bool HasChoices => IsWorksheet && _sheet.Checks.At(Place.Active.Row, Place.Active.Col) is { HasArrow: true };

    /// <summary>What is wrong with a formula, in words.</summary>
    internal string Explain(FormulaException wrong) => wrong.Function is { } f
        ? Loc.F(f.Min == f.Max ? "Typing_ArgumentsExactly" : f.Max > 200 ? "Typing_ArgumentsAtLeast" : "Typing_ArgumentsBetween", FunctionHelp.NameOf(f, Editor.Syntax.Hungarian), f.Min, f.Max)
        : wrong.Key is { } key ? Loc.F(key, [.. wrong.Args.Select(a => a is FunctionInfo g ? FunctionHelp.NameOf(g, Editor.Syntax.Hungarian) : a)])
        : Loc.Get("Typing_Wrong");

    /// <summary>Typing has ended: back to the cell it began in (clicking may have led to another sheet).</summary>
    public void ReturnTo(EditSession s)
    {
        Problem = null;
        if (Book.Sheets.Contains(s.Sheet) && s.Sheet != _sheet)
        {
            Show(s.Sheet);
            Reveal?.Invoke();
        }
        Raise(nameof(BarText));
    }

    // ---- Pictures ----

    public IReadOnlyList<PictureInfo> PicturesOf(Sheet sheet)
    {
        if (Shell.IsAway)
        {
            return _pictures.GetValueOrDefault(sheet).List ?? [];
        }
        if (!_pictures.TryGetValue(sheet, out var known) || known.Package != Book.Package || known.List?.Exists(p => p.Chart is { IsBehind: true }) == true)
        {
            var old = known.List?.Where(p => p.Image is not null).DistinctBy(p => p.Drawing.Image).ToDictionary(p => p.Drawing.Image!, p => p.Image);
            var drawings = Drawing.Of(sheet);
            var seen = new Dictionary<byte[], ImageSource?>();
            ImageSource? Seen(byte[] bytes) => seen.TryGetValue(bytes, out var image) ? image : seen[bytes] = old?.GetValueOrDefault(bytes) ?? Decode(bytes);
            var shapes = ShapePicture.Of(sheet, drawings);
            var list = drawings.Select(d => new PictureInfo(d, d.Image is null ? null : Seen(d.Image), Chart.Of(sheet, d) is { } chart ? new ChartInfo(chart, sheet) : null) { Slicer = ViewOf(sheet, d), Shape = shapes.GetValueOrDefault(d.Index) is { } shape && (d.Kind != DrawingKind.Picture || d.Image is not null && Seen(d.Image) is not null) ? new ShapeInfo(shape, sheet) : null }).ToList();
            SayTies(list);
            _pictures[sheet] = known = (Book.Package, list);
        }
        return known.List!;
    }

    /// <summary>A line between two shapes is known by what it connects.</summary>
    private static void SayTies(List<PictureInfo> list)
    {
        if (!list.Exists(p => p.Shape?.Part is { Begin: not null } or { End: not null }))
        {
            return;
        }
        var words = new Dictionary<int, string>();
        foreach (var p in list.Where(p => p.Shape is not null && p.Shape.Part is not { IsLine: true }))
        {
            foreach (var id in p.Shape!.Ids)
            {
                var own = p.Shape.Part.Children is null ? p.Label : p.Shape.WordsOf(id);
                words.TryAdd(id, own.Length == 0 ? p.Label : own.Length > 40 ? own[..40] + "…" : own);
            }
        }
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Shape?.Part is { } line && (line.Begin is not null || line.End is not null))
            {
                list[i] = list[i] with { Ties = (words.GetValueOrDefault(line.Begin?.Shape ?? 0, ""), words.GetValueOrDefault(line.End?.Shape ?? 0, "")) };
            }
        }
    }

    internal static ImageSource? Decode(byte[] bytes)
    {
        try
        {
            var image = new BitmapImage();
            // A small file can hold a picture of a billion points; a large photograph is made as small as is still sharp on any screen.
            const double sharp = 5e7;
            var head = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            var size = (double)head.PixelWidth * head.PixelHeight;
            if (size > 2e9)
            {
                return null;
            }
            image.BeginInit();
            if (size > sharp)
            {
                image.DecodePixelWidth = Math.Max(1, (int)(head.PixelWidth * Math.Sqrt(sharp / size)));
            }
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or ArgumentException or System.Runtime.InteropServices.COMException or OverflowException or InvalidOperationException)
        {
            // Drawings of the old Windows kinds (WMF, EMF) among others: only their place is shown.
            return null;
        }
    }

    // ---- Panel at the side ----

    /// <summary>The open panel (find, sort, format…); null when there is none.</summary>
    public PanelViewModel? Panel
    {
        get => _panel;
        private set => Set(ref _panel, value);
    }

    public void Open(PanelViewModel panel)
    {
        if (!FinishTyping())
        {
            // It has begun to listen already.
            panel.Closed();
            return;
        }
        if (!panel.WorksTogether && IsOnlyForOne())
        {
            panel.Closed();
            return;
        }
        Panel?.Closed();
        Panel = panel;
        PlaceChanged?.Invoke();
    }

    /// <summary>The keyboard goes back to the sheet, unless the panel covers it.</summary>
    internal void BackToSheet() => _view?.BackToSheet();

    public void ClosePanel()
    {
        Panel?.Closed();
        Panel = null;
        ForgetText();
        PlaceChanged?.Invoke();
        _view?.FocusSheet();
    }

    public IEnumerable<(int Row, int Col)> Matches(Sheet sheet) => Panel switch { FindPanel find => find.MatchesOn(sheet), RepeatsPanel repeats => repeats.MarkedOn(sheet), ChecksPanel checks => checks.MarkedOn(sheet), RelationsPanel relations => relations.MarkedOn(sheet), _ => [] };

    // ---- What the common window asks ----

    IDocumentModule IDocument.Module => SheetsModule;

    public FrameworkElement View
    {
        get
        {
            if (_view is null)
            {
                RelayCommand.MadeFor(Shell);
                _view = new WorkbookView(this);
            }
            return _view;
        }
    }

    public WorkbookView SheetView => (WorkbookView)View;

    public History History => Book.History;

    public bool IsBlank => OpenedFrom is null && !Book.History.IsDirty && !Book.History.CanRedo && !(_view?.Grid.Editor.Session is not null);

    public string SuggestedName => OpenedFrom is { } p ? Path.GetFileNameWithoutExtension(p) : Name ?? Loc.Get("Doc_New");

    /// <summary>What a workbook made of a template is called until it is saved.</summary>
    internal string? Name { get; init; }

    public bool EndEditing() => FinishTyping();

    public IEnumerable<SaveConcern> ConcernsAbout(string path, bool isOwnFile)
    {
        var name = Path.GetFileName(path);
        if (isOwnFile && !_isWritten && (SheetsModule.IsText(path) ? Book.IsOld : Book.Source != BookSource.Excel))
        {
            // It is called .xlsx, but a bank or another program has put something else into it: that would be gone.
            yield return new SaveConcern(Loc.Get("Concern_KindTitle"), Loc.F("Concern_KindText", name, Loc.Get("Kind_" + Book.Source)), Loc.Get("Concern_Overwrite"), Loc.Get("Save_AsCopy"), ".xlsx");
        }
        if (SheetsModule.IsText(path))
        {
            if (LosesInText())
            {
                yield return new SaveConcern(Loc.Get("Concern_CsvTitle"), Loc.F("Concern_CsvText", name, _sheet.Name), Loc.Get("Concern_CsvGo"), Loc.Get("Concern_AsXlsx"), ".xlsx");
            }
            yield break;
        }
        if (XlsxWriter.HasMacros(Book) && XlsxWriter.KindOf(path) is XlsxKind.Workbook or XlsxKind.Template)
        {
            yield return new SaveConcern(Loc.Get("Concern_MacroTitle"), Loc.F("Concern_MacroText", name), Loc.Get("Concern_MacroGo"), Loc.Get("Concern_AsXlsm"), ".xlsm");
        }
        if (isOwnFile && !_isWritten && Book.Notices.Contains("signature"))
        {
            yield return new SaveConcern(Loc.Get("Concern_SignTitle"), Loc.F("Concern_SignText", name), Loc.Get("Concern_Overwrite"), Loc.Get("Save_AsCopy"), Path.GetExtension(path).ToLowerInvariant());
        }
        if (isOwnFile && !_isWritten && Book.Notices.Contains("strict"))
        {
            yield return new SaveConcern(Loc.Get("Concern_StrictTitle"), Loc.F("Concern_StrictText", name), Loc.Get("Concern_Overwrite"), Loc.Get("Save_AsCopy"), Path.GetExtension(path).ToLowerInvariant());
        }
        if (Book.Lost.Count > 0 && !_knowsLost)
        {
            yield return new SaveConcern(Loc.Get("Concern_OldTitle"), Loc.F("Concern_OldText", name, LostText()), Loc.Get("Concern_OldGo"));
        }
    }

    /// <summary>The user has saved it already, knowing what is not in the new file.</summary>
    private bool _knowsLost;

    /// <summary>What an old file has and the new one will not have.</summary>
    private string LostText() => string.Join("; ", Book.Lost.Select(l => l == "formulas" ? Loc.F("Old_formulas", Book.LostFormulas) : Loc.Get("Old_" + l)));

    /// <summary>A text file holds the values of one sheet and nothing else.</summary>
    private bool LosesInText()
    {
        if (Book.Sheets.Count > 1 || _sheet.Merges.Count > 0 || Book.Tables.Count > 0 || Book.Package is not null || !_sheet.Links.IsEmpty
            || Book.Names.Any(n => !n.IsBuiltIn) || _sheet.IsProtected || _sheet.Sparks.All.Any() || FormatRule.Containers(_sheet.Xml).Any() || CellCheck.Elements(_sheet.Xml).Any())
        {
            return true;
        }
        var plain = Book.Styles[0];
        var fine = new Dictionary<int, bool>();
        foreach (var (_, _, cell) in _sheet.Cells.In(Area.Whole))
        {
            if (cell.Formula is not null || cell.Extra?.Rich is not null)
            {
                return true;
            }
            if (!fine.TryGetValue(cell.Style, out var ok))
            {
                var s = Book.Styles[cell.Style];
                fine[cell.Style] = ok = s with { Format = plain.Format, FormatId = plain.FormatId } == plain;
            }
            if (!ok)
            {
                return true;
            }
        }
        return false;
    }

    public byte[] Write(string path)
    {
        if (SheetsModule.IsText(path))
        {
            return Csv.Write(Book, _sheet, path.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : Editor.Syntax.Argument);
        }
        RememberViews();
        return XlsxWriter.Write(Book, XlsxWriter.KindOf(path), _sheet, Path.GetDirectoryName(path));
    }

    private void RememberViews()
    {
        foreach (var (sheet, place) in _places)
        {
            sheet.LastView = place.AsView();
        }
    }

    public void Verify(string path, byte[] written)
    {
        if (!SheetsModule.IsText(path))
        {
            XlsxWriter.Verify(Book, written);
        }
    }

    public void Saved(string path)
    {
        _knowsLost |= !SheetsModule.IsText(path);
        _isWritten = true;
        // What has been chosen in one that had no folder so far says the whole way.
        Book.HomeFolder ??= Path.GetDirectoryName(path);
    }

    /// <summary>The file of the workbook is one this program has written.</summary>
    private bool _isWritten;

    public (string Extension, Func<byte[]> Content) RecoveryCopy(CancellationToken stop)
    {
        RememberViews();
        var macros = XlsxWriter.HasMacros(Book);
        return (macros ? ".xlsm" : ".xlsx", XlsxWriter.Prepare(Book, macros ? XlsxKind.MacroWorkbook : XlsxKind.Workbook, _sheet, stop, OwnFolder));
    }

    /// <summary>The menu of the right button.</summary>
    /// <param name="grid">Where.</param>
    /// <param name="atCell">Opened with the keyboard.</param>
    /// <param name="word">The word under the mouse that looks wrong: what can be done about it comes first.</param>
    public void ShowCellMenu(SheetGrid grid, bool atCell = false, WordSpot? word = null)
    {
        var menu = Ribbon.CellMenu(this, atCell ? FirstWrong(Place.Active) : word);
        if (atCell && grid.RectOf(Place.Active.Row, Place.Active.Col) is { } r)
        {
            menu.PlacementRectangle = r;
            WorkbookView.Open(menu, grid, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            return;
        }
        WorkbookView.Open(menu, grid, System.Windows.Controls.Primitives.PlacementMode.MousePoint);
    }

    public void ShowPrintPage(bool pdf = false)
    {
        if (SheetNotice is { } notice)
        {
            Shell.ShowToast(notice);
            return;
        }
        Shell.Show(new Printing.PrintPage(this, pdf));
    }

    public void ShowPlace(Step step)
    {
        if (step.Before is not Editor.Place where || !Book.Sheets.Contains(where.Sheet) || where.Sheet.State != SheetState.Visible)
        {
            return;
        }
        Show(where.Sheet);
        if (IsWorksheet && where.Drawing is { } d && PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == d.Index && Editor.IsSameName(p.Drawing.Name, d.Name)) is { } drawing)
        {
            // The step was about a picture: that is what one goes on with, and not the cell below it.
            ChoosePicture(drawing);
            RevealPicture();
        }
        else if (IsWorksheet && where.Area is { } a && (a != Area.Of(0, 0) || step.Name is "undo.type" or "undo.together" or "undo.spelling" or Editor.AutoCorrectStep))
        {
            Place.Select(a);
            Reveal?.Invoke();
        }
    }

    public void Activate()
    {
        if (_isGivenBack && _view is not null && Window.GetWindow(_view) is { IsActive: false } window)
        {
            // It gets the keyboard as soon as the user goes there, and not before.
            FocusManager.SetFocusedElement(window, _view.Grid);
            return;
        }
        _view?.FocusSheet();
    }

    public void Closed()
    {
        _isClosed = true;
        StopStarts(say: false);
        EndRecording();
        EndWords();
        Loc.Instance.PropertyChanged -= OnLanguage;
        Book.Changed -= OnBookChanged;
        Book.RuleTimes.GivenUp -= OnRuleGivenUp;
        EndSum();
        Book.History.Changing -= EndSum;
        _sumTimer.Stop();
        _panelTimer.Stop();
        Panel?.Closed();
        _view?.Grid.Detach();
    }
}
