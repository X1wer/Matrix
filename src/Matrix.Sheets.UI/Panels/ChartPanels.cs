// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A panel for which cells are selected in the sheet. Where it covers the sheet, a bar takes its place meanwhile.</summary>
public interface IPicksCells
{
    bool IsPicking { get; }

    /// <summary>What is to be selected.</summary>
    string PickHint { get; }

    /// <summary>What the button says: begin, or done.</summary>
    string PickText { get; }

    /// <summary>What is selected at the moment.</summary>
    string Picked { get; }

    /// <summary>Begins to pick, and says that it is done.</summary>
    ICommand PickCommand { get; }

    /// <summary>Goes back to the panel, with what is selected now or with what there was before.</summary>
    void EndPicking(bool keep);
}

/// <summary>A kind of chart to choose, with a small picture of the user's own numbers in it.</summary>
public sealed class FormChoice(ChartForm form) : ObservableObject
{
    private ChartInfo? _sample;

    public ChartForm Form { get; } = form;

    public string Text => Loc.Get("ChartForm_" + Form.Key);

    public ChartInfo? Sample { get => _sample; set => Set(ref _sample, value); }

    public void Rename() => Raise(nameof(Text));

    public override string ToString() => Text;
}

/// <summary>A column (or row) that can be drawn as a series.</summary>
public sealed class LineChoice(ChartDataPanel panel, int line, string text) : ObservableObject
{
    private bool _on;
    private bool _free = true;

    public int Line { get; } = line;

    public string Text { get; } = text;

    public bool IsOn
    {
        get => _on;
        set
        {
            if (Set(ref _on, value))
            {
                panel.Tick();
            }
        }
    }

    /// <summary>The last one that is drawn cannot be taken away.</summary>
    public bool IsFree { get => _free; private set => Set(ref _free, value); }

    /// <summary>Takes over what is so, without this being a wish of the user.</summary>
    internal void Read(bool on, bool free)
    {
        IsFree = free;
        if (_on != on)
        {
            _on = on;
            Raise(nameof(IsOn));
        }
    }

    public override string ToString() => Text;
}

/// <summary>What making a chart and changing one have in common: the kinds, and the cells that are drawn.</summary>
public abstract class ChartDataPanel : PanelViewModel, IPicksCells
{
    private const int MostLines = 60;
    private bool _reading;

    protected ChartDataPanel(WorkbookViewModel book, string titleKey)
        : base(book, titleKey)
    {
        PickCommand = new RelayCommand(Pick);
        SwapCommand = new RelayCommand(Swap, () => Source is { } s && s.Points.Count <= ChartSource.MaxSeries);
        FormsCommand = new RelayCommand(() =>
        {
            _allForms = !_allForms;
            RaiseAll();
        });
    }

    public ICommand PickCommand { get; }

    /// <summary>The series go in the other direction.</summary>
    public ICommand SwapCommand { get; }

    public override bool StartsAtTop => true;

    // ---- The kind ----

    /// <summary>The kinds there are; those that cannot show a pivot table are not offered for one.</summary>
    public IReadOnlyList<FormChoice> Forms => IsOfPivot ? _ofPivot : _forms;

    private static readonly IReadOnlyList<ChartForm> PivotForms = [.. ChartForm.Offered.Where(Editor.CanShowPivot)];

    private readonly IReadOnlyList<FormChoice> _forms = [.. ChartForm.Offered.Select(f => new FormChoice(f))], _ofPivot = [.. PivotForms.Select(f => new FormChoice(f))];

    /// <summary>The chart shows a pivot table.</summary>
    protected virtual bool IsOfPivot => false;

    private bool _allForms;
    private IReadOnlyList<FormChoice> _shownForms = [];

    /// <summary>The everyday kinds, and the one there is; all of them when one has asked for more.</summary>
    public IReadOnlyList<FormChoice> ShownForms
    {
        get
        {
            List<FormChoice> now = [.. Forms.Where(f => _allForms || IsOfPivot || f.Form.IsEveryday || f.Form == Current)];
            // The same list as long as nothing changes, so that the keyboard stays where it is.
            return _shownForms = now.SequenceEqual(_shownForms) ? _shownForms : now;
        }
    }

    public bool HasMoreForms => !IsOfPivot;

    public ICommand FormsCommand { get; }

    public string FormsText => Loc.Get(_allForms ? "Chart_FormsLess" : "Chart_FormsMore");

    /// <summary>How to read a kind of chart one does not meet every day; null for the others.</summary>
    public string? Reading => Current is { Kind: ChartKind.Box or ChartKind.Stock or ChartKind.Surface or ChartKind.Contour or ChartKind.Treemap or ChartKind.Sunburst or ChartKind.Funnel } or { Kind: ChartKind.Bar, Lines: true } ? Loc.Get("ChartRead_" + Current.Key.Replace("SurfaceLines", "Surface", StringComparison.Ordinal).Replace("ContourLines", "Contour", StringComparison.Ordinal)) : null;

    /// <summary>Which columns are taken for which prices of a stock.</summary>
    public virtual string? Prices => Current?.Kind == ChartKind.Stock && Source is { Prices.Count: > 0 } s ? Loc.F("Chart_Prices", Told(s, s.Prices)) : null;

    /// <summary>"opening price: B, highest price: C …", by the headings of the columns.</summary>
    protected static string Told(ChartSource s, IEnumerable<(PriceRole Role, int Line)> prices) =>
        string.Join(", ", prices.Select(p => $"{Loc.Get("ChartPrice_" + p.Role)}: {s.TitleOf(p.Line) ?? Loc.F(s.InRows ? "Chart_RowNamed" : "Chart_ColNamed", s.PlaceOf(p.Line))}"));

    /// <summary>The text for a chart that needs more series than there are.</summary>
    protected static string TooFew(ChartForm form) => Loc.Get(form.Kind == ChartKind.Stock ? "refused.chartStock" : form.IsSurface ? "refused.chartSurface" : form.Points == true ? "refused.chartOnePoint" : "refused.chartOneSeries");

    /// <summary>The form it has; null for one that is not among those offered.</summary>
    protected abstract ChartForm? Current { get; }

    protected abstract void Choose(ChartForm form);

    public FormChoice? Form
    {
        get => Forms.FirstOrDefault(f => f.Form == Current);
        set
        {
            if (value is not null && value.Form != Current)
            {
                Choose(value.Form);
            }
        }
    }

    /// <summary>What the chosen kind is good for.</summary>
    public string Use => Form is { } f ? Loc.Get("ChartUse_" + f.Form.Key) : Loc.Get(Current is null ? "Chart_Mixed" : "Chart_Other");

    /// <summary>A small picture of the user's own numbers; of made-up ones when there are not enough of them.</summary>
    protected static ChartInfo SampleOf(ChartSource s, ChartForm form, int points = 8)
    {
        if (s.For(form).Lines.Count >= form.Least)
        {
            return new ChartInfo(Editor.SketchChart(s.Sheet, form, SmallFor(s, form, points), "", bare: true), s.Sheet);
        }
        return ExampleOf(form);
    }

    protected static ChartInfo ExampleOf(ChartForm form) => Editor.ExampleChart(form) is var (chart, sheet) ? new ChartInfo(chart, sheet) : null!;

    // ---- The cells ----

    /// <summary>What is drawn; null when it is not a plain block of cells.</summary>
    protected ChartSource? Source { get; set; }

    /// <summary>The same with the series that could be drawn as well.</summary>
    protected ChartSource? Everything { get; set; }

    /// <summary>The user wants other series or another direction.</summary>
    protected abstract void Take(ChartSource source);

    protected abstract void Pick();

    public abstract bool IsPicking { get; }

    public string Picked => SourceText;

    public abstract void EndPicking(bool keep);

    public string PickHint => Loc.Get("Chart_Picking");

    public string PickText => Loc.Get(IsPicking ? "Check_PickDone" : "Chart_Pick");

    public abstract string SourceText { get; }

    protected string AddressOf(ChartSource s) => (s.Sheet == Book.Sheet ? "" : s.Sheet.Name + ": ") + s.Address;

    public ObservableCollection<LineChoice> Lines { get; } = [];

    /// <summary>A pie shows one series only: it is chosen from a list, not ticked. So do the newer kinds.</summary>
    public bool IsSingle => Current is { IsOfOne: true } && Lines.Count > 1;

    /// <summary>Of bubbles the columns belong together: which is for what is told in words.</summary>
    public string? Bubbles
    {
        get
        {
            if (Current?.Kind != ChartKind.Bubble || Source?.For(Current) is not { } s || s.Lines.Count == 0)
            {
                return null;
            }
            string NameOf(int line) => s.TitleOf(line) is { } name ? name : Loc.F(s.InRows ? "Chart_RowNamed" : "Chart_ColNamed", s.PlaceOf(line));
            var (first, size) = s.SeriesFor(ChartKind.Bubble)[0];
            return Loc.F("Chart_Bubbles", s is { LabelsAreNumbers: true } ? NameOf(s.Labels[0]) : Loc.Get("Chart_BubblesInOrder"), NameOf(first), size is { } z ? NameOf(z) : Loc.Get("Chart_BubblesAlike"));
        }
    }

    public bool HasTicks => Lines.Count > 1 && !IsSingle && Bubbles is null;

    public bool CanSwap => Source is not null;

    public string LinesText => Loc.Get(Source is { InRows: true } ? "Chart_Rows" : "Chart_Cols");

    public string? LinesMore => Everything is { } e && e.Lines.Count > MostLines ? Loc.F("Chart_LinesMore", e.Lines.Count, MostLines) : null;

    public LineChoice? Single
    {
        get => Lines.FirstOrDefault(l => l.IsOn);
        set
        {
            if (!_reading && value is not null && value != Single && Everything is { } all)
            {
                Take(all.Only([value.Line]));
            }
        }
    }

    internal void Tick()
    {
        if (!_reading && Everything is { } all && Source is { } now)
        {
            // Those there is no room for in the list stay as they are.
            var listed = Lines.Select(l => l.Line).ToHashSet();
            var on = Lines.Where(l => l.IsOn).Select(l => l.Line).ToHashSet();
            Take(all.Only(all.Lines.Where(l => listed.Contains(l) ? on.Contains(l) : now.Lines.Contains(l))));
        }
    }

    private void Swap()
    {
        if (Source is { } s)
        {
            Take(s.Turned);
        }
    }

    /// <summary>Enough of the numbers for a small picture: how often something comes shows with many of them only.</summary>
    protected static ChartSource SmallFor(ChartSource s, ChartForm form, int points = 8) => form.Kind switch
    {
        ChartKind.Histogram => s.Small(1, 400),
        ChartKind.Box => s.Small(3, 400),
        ChartKind.Treemap or ChartKind.Sunburst => s.For(form).Small(1, 40),
        ChartKind.Stock => s.For(form).Small(5, points),
        ChartKind.Surface or ChartKind.Contour => s.Small(8, 8),
        _ => s.Small(form.IsNewer ? 1 : 4, points),
    };

    /// <summary>The list of series as it is now. Where it has the same lines, the choices stay the same objects, so the keyboard stays where it is.</summary>
    protected void ReadLines()
    {
        _reading = true;
        var lines = Everything?.Lines.Take(MostLines).ToList() ?? [];
        string TextOf(int line) => Everything!.TitleOf(line) is { } name ? name : Loc.F(Everything.InRows ? "Chart_RowNamed" : "Chart_ColNamed", Everything.PlaceOf(line));
        var texts = lines.Select(TextOf).ToList();
        if (!Lines.Select(l => (l.Line, l.Text)).SequenceEqual(lines.Zip(texts)))
        {
            Lines.Clear();
            foreach (var (line, text) in lines.Zip(texts))
            {
                Lines.Add(new LineChoice(this, line, text));
            }
        }
        var drawn = Source?.Lines.ToHashSet() ?? [];
        var single = Current is { IsOfOne: true };
        foreach (var l in Lines)
        {
            var on = single ? Source!.Lines[0] == l.Line : drawn.Contains(l.Line);
            l.Read(on, !on || drawn.Count > 1);
        }
        _reading = false;
    }

    public override void LanguageChanged()
    {
        foreach (var f in _forms.Concat(_ofPivot))
        {
            f.Rename();
        }
        base.LanguageChanged();
    }
}

/// <summary>A new chart in three steps: which cells, which kind, what it is called.</summary>
public sealed class NewChartPanel : ChartDataPanel
{
    private ChartForm _form = ChartForm.Offered[0];
    private string? _title;
    private string? _problem;
    private bool _picking;
    private (Sheet Sheet, IReadOnlyList<Area> Areas)? _for;

    public NewChartPanel(WorkbookViewModel book)
        : base(book, "Chart_NewTitle")
    {
        MakeCommand = new RelayCommand(Make, () => HasSource && FormProblem is null);
        Read();
    }

    public ICommand MakeCommand { get; }

    public override ICommand? DefaultCommand => MakeCommand;

    // ---- 1. The cells ----

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    public bool HasSource => Source is not null || _table is not null;

    /// <summary>Why the chosen kind cannot be made of these cells; null when it can.</summary>
    public string? FormProblem => Source is { } s && s.For(_form).Lines.Count < _form.Least ? TooFew(_form) : null;

    public override string SourceText => _table is { } t ? Loc.F("Chart_OfTable", A1.Range(t.Full)) : Source is { } s ? AddressOf(s) : Problem ?? "";

    public string Step1Hint => Loc.Get(IsOfTable ? "Chart_Step1Table" : "Chart_Step1Hint");

    /// <summary>The active cell is in this pivot table: the chart will show it, and follow it.</summary>
    private Pivots.PivotTable? _table;

    protected override bool IsOfPivot => _table is not null;

    public bool IsOfTable => _table is not null;

    /// <summary>The cells belong to a pivot table that cannot be worked out here: an ordinary chart is made of them.</summary>
    public string? StillText { get; private set; }

    public override bool IsPicking => _picking;

    /// <summary>The panel has followed the selection already.</summary>
    public override void EndPicking(bool keep)
    {
        if (_picking)
        {
            Pick();
        }
    }

    /// <summary>The panel follows the selection anyway; this only brings the sheet to the front where the panel covers it.</summary>
    protected override void Pick()
    {
        if (!Book.FinishTyping() || !Book.IsWorksheet)
        {
            return;
        }
        _picking = !_picking;
        RaiseAll();
        Book.SheetView.Arrange();
        if (_picking)
        {
            // The arrow keys are for the cells now, not for a picture on the sheet.
            Book.ChoosePicture(null);
            // With large letters only a few cells fit: those selected now are among them.
            Book.SheetView.UpdateLayout();
            Book.SheetView.Grid.BringIntoView(Book.Place.Areas[0].Row1, Book.Place.Areas[0].Col1);
            Book.SheetView.FocusSheet();
        }
    }

    private void Read()
    {
        try
        {
            _for = (Book.Sheet, [.. Book.Place.Areas]);
            (_table, StillText) = (null, null);
            if (Book.CurrentPivot is { } table && Book.Place.Areas.All(a => a.IsSingle || table.Full.Contains(a)))
            {
                if (table.IsUnderstood && Editor.SizeOfChart(table) is ({ } series, { } points) && (series == 0 || points == 0))
                {
                    (_table, Source, Everything, Problem) = (null, null, null, Loc.Get("refused.chartPivotEmpty"));
                    Show();
                    return;
                }
                if (table.IsUnderstood)
                {
                    (_table, Source, Everything, Problem) = (table, null, null, null);
                    _form = Editor.CanShowPivot(_form) ? _form : ChartForm.Offered[0];
                    Show();
                    return;
                }
                StillText = Loc.Get("Chart_TableStill");
            }
            Source = Everything = Editor.ChartSourceFor(Book.Sheet, Book.Place.Areas);
            Problem = null;
        }
        catch (EditRefusedException e)
        {
            Source = Everything = null;
            Problem = Loc.F(e.Key, e.Args);
        }
        Show();
    }

    protected override void Take(ChartSource source)
    {
        if (source.InRows != Everything!.InRows)
        {
            source = Everything = Everything.Turned;
        }
        Source = source;
        Show();
    }

    private void Show()
    {
        ReadLines();
        foreach (var f in Forms)
        {
            f.Sample = _table is { } t ? new ChartInfo(Editor.SketchChart(t, f.Form, "", bare: true, most: 40), t.Sheet) : Source is { } s ? SampleOf(s, f.Form) : null;
        }
        RaiseAll();
    }

    public override void PlaceChanged()
    {
        if (_for is not { } f || f.Sheet != Book.Sheet || !f.Areas.SequenceEqual(Book.Place.Areas))
        {
            Read();
        }
    }

    public override void ContentChanged()
    {
        var (before, all) = (Source, Everything);
        Read();
        // What has been chosen here stays when the cells are the same.
        if (before is not null && all is not null && Everything is { } now && now.Address == all.Address && (now.Top, now.Left) == (all.Top, all.Left))
        {
            Everything = now.InRows == before.InRows ? now : now.Turned;
            Source = Everything.Only(before.Lines);
            Show();
        }
    }

    public override void LanguageChanged()
    {
        // Columns without a name, and the reason why nothing can be drawn, are told in the other language.
        ContentChanged();
        base.LanguageChanged();
    }

    // ---- 2. The kind ----

    protected override ChartForm? Current => _form;

    protected override void Choose(ChartForm form)
    {
        _form = form;
        ReadLines();
        RaiseAll();
    }

    // ---- 3. What it is called ----

    /// <summary>What it would be called by itself: the text above the list, or the name of the only series.</summary>
    private string Suggested => _table is { } t ? Editor.TitleOfChart(t) : Source is not { } s ? "" : s.Caption.Length > 0 ? s.Caption : s.Lines.Count == 1 || _form.IsOfOne ? s.TitleOf(s.Lines[0]) ?? "" : "";

    public string TitleText
    {
        get => _title ?? Suggested;
        set
        {
            _title = value == Suggested ? null : value;
            Raise();
        }
    }

    // ---- Done ----

    private void Make()
    {
        if (_table is { } table)
        {
            _picking = false;
            // The name of the value is not typed in: it goes along when something else is worked out.
            Book.AddPivotChart(table, _form, _title is null ? null : TitleText.Trim());
            return;
        }
        if (Source is not { } s || s.Sheet != Book.Sheet || FormProblem is not null)
        {
            return;
        }
        s = _form.IsOfOne ? s.Only([s.Lines[0]]) : s;
        // A name nobody has written stays that of the series, and follows it.
        var title = _title is null && s.Caption.Length == 0 && s.Lines.Count == 1 ? null : TitleText.Trim();
        _picking = false;
        Book.AddChart(_form, s, title);
    }
}

/// <summary>A series, slice or point that can be coloured, with the colour it has.</summary>
public sealed record PaintChoice(int Series, int? Point, string Text, Brush? Now)
{
    public override string ToString() => Text;
}

/// <summary>An axis of the chart: its words, and where its numbers begin and end.</summary>
public sealed class AxisItem(string id, string heading, bool hasLimits, bool hasTitle = true) : ObservableObject
{
    private string _title = "";
    private string _min = "";
    private string _max = "";

    public string Id { get; } = id;

    public string Heading { get; } = heading;

    public bool HasLimits { get; } = hasLimits;

    public bool HasTitle { get; } = hasTitle;

    public string TitleText { get => _title; set => Set(ref _title, value); }

    public string Min { get => _min; set => Set(ref _min, value); }

    public string Max { get => _max; set => Set(ref _max, value); }

    /// <summary>What the chart has; anything else has been typed.</summary>
    internal (string Title, string Min, string Max) Kept { get; private set; } = ("", "", "");

    internal void Read(string title, string min, string max)
    {
        // What is being typed stays.
        TitleText = TitleText == Kept.Title ? title : TitleText;
        if ((Min, Max) == (Kept.Min, Kept.Max))
        {
            (Min, Max) = (min, max);
        }
        Kept = (title, min, max);
    }
}

/// <summary>
/// The chosen chart: its kind, words, colours, axes and cells. There is no button to be pressed at the end: every change
/// is seen at once, and can be undone.
/// </summary>
public sealed partial class ChartPanel : ChartDataPanel
{
    public override bool IsEntered => true;

    private const int MostPaints = 60;

    private readonly Action _changed;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private (Sheet Sheet, int Index, string Name)? _of;
    private PictureInfo? _info;
    private string _title = "";
    private string _keptTitle = "";
    private bool _busy;
    private bool _more;
    private string? _problem;
    private long _tried = -1;
    private long _titled = -1;
    private (int Series, int? Point) _paint;
    private (ChartInfo Info, ChartData Data)? _sampled;

    /// <summary>Where the user came from, and what was selected first, while other cells are picked.</summary>
    private (Sheet Home, Sheet Sheet, IReadOnlyList<Area> Areas)? _picking;
    private ChartSource? _picked;

    public ChartPanel(WorkbookViewModel book)
        : base(book, "Chart_Title")
    {
        PaintCommand = new RelayCommand(c => Paint((int)c!), _ => HasChart);
        MoreCommand = new RelayCommand(() => HasMore = !HasMore);
        CancelPickCommand = new RelayCommand(() => StopPicking(false), () => IsPicking);
        _changed = Read;
        _typing.Tick += (_, _) =>
        {
            if (Book.Shell.IsBusy)
            {
                return;
            }
            _typing.Stop();
            CommitTitle();
        };
        book.ContentChanged += _changed;
        book.PictureChosen += Follow;
        Follow();
    }

    public ICommand PaintCommand { get; }

    public ICommand MoreCommand { get; }

    public ICommand CancelPickCommand { get; }

    public ICommand NewCommand => Book.NewChartCommand;

    public ICommand EnlargeCommand => Book.EnlargeCommand;

    public ICommand SaveCommand => Book.SaveChartCommand;

    public ICommand PicturesCommand => Book.PicturesCommand;

    public ICommand DeleteCommand => Book.DeletePictureCommand;

    public override ICommand? DefaultCommand => field ??= new RelayCommand(Commit);

    public override void Closed()
    {
        StopPicking(false, closing: true);
        Commit();
        _typing.Stop();
        Book.ContentChanged -= _changed;
        Book.PictureChosen -= Follow;
    }

    // ---- Which chart ----

    public bool HasChart => _info is not null;

    public bool IsEditing => HasChart && !IsPicking;

    public bool IsLost => !HasChart && !IsPicking;

    /// <summary>A chart that is a sheet of its own is deleted with the sheet, and has no place to be moved to.</summary>
    public bool IsOnSheet => _of?.Sheet.IsWorksheet == true;

    public bool CanMake => Book.IsWorksheet;

    private Chart? Chart => _info?.Chart?.Chart;

    private void Follow()
    {
        if (_busy || IsPicking)
        {
            return;
        }
        var now = Book.CurrentChart;
        var of = now is null ? ((Sheet, int, string)?)null : (Book.Sheet, now.Drawing.Index, now.Name);
        if (of != _of)
        {
            (_of, _paint, _tried, _titled) = (of, (0, null), -1, -1);
            Axes.Clear();
            ForgetSeries();
            _title = _keptTitle;
            Problem = null;
        }
        Read();
    }

    private void Read()
    {
        if (_busy)
        {
            return;
        }
        _info = _of is { } o && Book.Book.Sheets.Contains(o.Sheet) ? Book.PicturesOf(o.Sheet).FirstOrDefault(p => p.Chart is not null && p.Drawing.Index == o.Index && p.Name == o.Name) : null;
        if (IsPicking)
        {
            if (_info is null)
            {
                StopPicking(false);
            }
            return;
        }
        Source = Everything = null;
        if (_info is { Chart: { } info })
        {
            Source = ChartSource.Of(info.Chart, _of!.Value.Sheet);
            Everything = Source is null ? null : Editor.ChartChoices(Source);
            var title = info.Data.Title;
            // A space typed last is not in the chart, but stays in the field: a word may follow.
            if (_title == _keptTitle && _title.Trim() != title.Trim())
            {
                _title = title;
            }
            _keptTitle = _title.Trim() == title.Trim() ? _title : title;
            ReadAxes(info);
            ReadPaints(info);
            ReadSeries(info);
        }
        ReadTie();
        ReadLines();
        RaiseAll();
        Book.SheetView.Dispatcher.BeginInvoke(ReadSamples, DispatcherPriority.Background);
    }

    /// <summary>The small pictures show this chart in the other kinds. They are made when there is nothing else to do.</summary>
    private void ReadSamples()
    {
        if (Book.Shell.IsAway)
        {
            Book.Shell.WhenBack(ReadSamples);
            return;
        }
        if (_info is not { Chart: { } info } || _of is not { } o || _sampled is { } s && s.Info == info && ReferenceEquals(s.Data, info.Data))
        {
            return;
        }
        _sampled = (info, info.Data);
        var isLarge = info.Data.Series.Sum(x => x.Values.Count) > 1500;
        foreach (var f in Forms)
        {
            if (isLarge && Tie is not { IsUnderstood: true } && Source is { } source)
            {
                f.Sample = SampleOf(source, f.Form, 40);
                continue;
            }
            var chart = isLarge && Tie is { IsUnderstood: true } table ? Editor.SketchChart(table, f.Form, "", bare: true, most: 40) : Editor.SketchChart(o.Sheet, _info.Drawing, f.Form, bare: true);
            f.Sample = chart is null ? ExampleOf(f.Form) : new ChartInfo(chart, o.Sheet);
        }
    }

    public override void SheetChanged() => Follow();

    // ---- Changing it ----

    /// <summary>Carries out a change of the chart; a refusal is told in the panel where it can be, otherwise below the sheet.</summary>
    private bool Change(Action<Sheet, Files.Drawing> edit)
    {
        if (_busy || _of is not { } o || _info is not { } info)
        {
            return false;
        }
        _busy = true;
        try
        {
            return Book.Do(() => edit(o.Sheet, info.Drawing));
        }
        finally
        {
            _busy = false;
            Read();
        }
    }

    protected override ChartForm? Current => Chart is { } c ? ChartForm.Of(c) : null;

    /// <summary>
    /// Going along the pictures with the arrow keys tries one kind after the other. Each of them starts from the chart as
    /// it was before, so nothing is lost on the way (a pie has no axes), and undoing takes back all of it at once.
    /// </summary>
    protected override void Choose(ChartForm form)
    {
        var history = Book.Book.History;
        if (_busy || !Book.FinishTyping())
        {
            return;
        }
        if (_tried == history.Position && history.UndoName == "undo.chartForm")
        {
            _busy = true;
            history.Undo();
            _busy = false;
            Read();
        }
        _tried = -1;
        if (Current != form && ChangeAndTell((s, d) => Editor.SetChartForm(s, d, form)))
        {
            _tried = history.Position;
        }
        RaiseAll();
    }

    /// <summary>Does something that may cost the chart more than was asked for, and tells what is gone.</summary>
    /// <param name="key">What it says.</param>
    private bool ChangeAndTell(Action<Sheet, Files.Drawing> edit, string key = "Chart_Lost")
    {
        var was = Chart;
        if (!Change(edit))
        {
            return false;
        }
        if (was is not null && Chart is { } now && !ReferenceEquals(was, now) && Editor.LostBetween(was, now) is { Count: > 0 } lost)
        {
            Book.Shell.ShowToast(Loc.F(key, string.Join(", ", lost.Select(l => Loc.Get("ChartLost_" + l)))));
        }
        return true;
    }

    protected override void Take(ChartSource source) => ChangeAndTell((s, d) => Editor.SetChartSource(s, d, source), "Chart_LostCells");

    // ---- Words ----

    public string TitleText
    {
        get => _title;
        set
        {
            if (Set(ref _title, value))
            {
                _typing.Stop();
                _typing.Start();
            }
        }
    }

    private void CommitTitle()
    {
        if (_title.Trim() == _keptTitle.Trim() || _busy || _of is not { } o || _info is not { } info)
        {
            return;
        }
        var history = Book.Book.History;
        void Write() => Editor.SetChartTitle(o.Sheet, info.Drawing, _title);
        _busy = true;
        try
        {
            // Going on typing after a pause is still the same step.
            if (_titled == history.Position && history is { UndoName: "undo.chartTitle", CanRedo: false, IsDirty: true })
            {
                history.Extend(Write);
            }
            else
            {
                Write();
            }
            _titled = history.Position;
            _keptTitle = _title;
        }
        catch (EditRefusedException e)
        {
            _title = _keptTitle;
            Book.Refuse(e);
        }
        finally
        {
            _busy = false;
        }
        Read();
    }

    /// <summary>What has been typed counts when one goes on to something else.</summary>
    public override void Commit()
    {
        if (_busy)
        {
            return;
        }
        _typing.Stop();
        CommitTitle();
        CommitAxes();
        CommitSeries();
    }

    public override void FieldLeft() => Commit();

    public IReadOnlyList<Option<string>> Legends => [new("", Loc.Get("Chart_LegendNone")), .. ((Side[])[Side.Right, Side.Bottom, Side.Top, Side.Left]).Select(s => new Option<string>(s.ToString(), Loc.Get("ChartSide_" + s)))];

    public Option<string>? Legend
    {
        get => Legends.First(l => l.Value == (Chart?.Legend?.Side.ToString() ?? ""));
        set
        {
            if (value is not null && Chart is { } c && value.Value != (c.Legend?.Side.ToString() ?? ""))
            {
                Change((s, d) => Editor.SetChartLegend(s, d, value.Value.Length == 0 ? null : Enum.Parse<Side>(value.Value)));
            }
        }
    }

    /// <summary>Numbers beside the marks; in round charts the parts of the whole.</summary>
    public bool Values
    {
        get => Chart is { } c && c.Groups.Any(g => g.Series.Any(s => s.Labels is { } l && (l.Value || l.Percent || l.Category && !g.IsTree || l.Size)));
        set
        {
            if (value != Values)
            {
                Change((s, d) => Editor.SetChartLabels(s, d, value));
            }
        }
    }

    /// <summary>Beside prices and on a surface numbers would only be in the way; one points at them.</summary>
    public bool CanValues => Chart is { } c && !c.Groups.Any(g => g.IsSurface || g.Kind == ChartKind.Stock);

    public string ValuesText => Loc.Get(Chart?.Groups[0].IsRound == true ? "Chart_Percents" : "Chart_Values");

    // ---- Colours ----

    public IReadOnlyList<PaintChoice> Paints { get; private set; } = [];

    public PaintChoice? PaintOf
    {
        get => Paints.FirstOrDefault(p => (p.Series, p.Point) == _paint) ?? Paints.FirstOrDefault();
        set
        {
            if (value is not null)
            {
                _paint = (value.Series, value.Point);
                Raise();
            }
        }
    }

    public string PaintText => Loc.Get(Paints is [{ Point: not null }, ..] ? "Chart_PaintPoint" : "Chart_PaintSeries");

    private void ReadPaints(ChartInfo info)
    {
        var (chart, data) = (info.Chart, info.Data);
        static Brush? BrushOf(Rgb? c)
        {
            if (c is not { } rgb)
            {
                return null;
            }
            var brush = new SolidColorBrush(CellPainter.ToColor(rgb));
            brush.Freeze();
            return brush;
        }
        // Of a pie only the first series is drawn.
        if (data.Series is [{ Group.Kind: ChartKind.Waterfall } falls, ..])
        {
            // All that go up, all that go down, and the sums; numbered from −1 downwards.
            Paints = [.. Enumerable.Range(0, falls.Values.Count).Where(i => falls.Values[i] is not null).Select(i => (Kind: Chart.ChangeAt(falls, i), Point: i)).GroupBy(p => p.Kind).OrderBy(g => g.Key)
                .Select(g => new PaintChoice(falls.Series.Index, -1 - (int)g.Key, data.NameOf(g.Key), BrushOf(ColorOf(g.First().Point, g.Key))))];

            Rgb? ColorOf(int point, ChartChange kind) => (falls.Series.Points.TryGetValue(point, out var own) ? own.Look.Fill : default).Or(falls.Series.Look.Fill).Or(chart.Automatic((int)kind)).Value;
        }
        else if (data.Series is [{ Tree: { } tree } trunk, ..])
        {
            // The outermost groups; what is in them has the same colour.
            Rgb? ColorOf(ChartBranch b) => (trunk.Series.Points.TryGetValue(b.Number, out var own) ? own.Look.Fill : default).Or(trunk.Series.Look.Fill).Or(chart.Automatic(tree.Top.Parts.ToList().IndexOf(b))).Value;
            Paints = [.. tree.Top.Parts.Where(b => b.Sum > 0).Take(MostPaints).Select(b => new PaintChoice(trunk.Series.Index, b.Number, b.Name.Length > 0 ? b.Name : Loc.F("Chart_Point", b.Number + 1), BrushOf(ColorOf(b))))];
        }
        else if (chart.Groups[0].IsSurface && data.Series.Count > 1)
        {
            Paints = [.. ChartLayout.BandsOf(chart, data).Select(b => new PaintChoice(data.Series[0].Series.Index, b.Number, b.Text, BrushOf(b.Color)))];
        }
        else if (chart.Groups.FirstOrDefault(g => g.Kind == ChartKind.Stock) is { } prices)
        {
            var one = prices.Series[0].Index;
            var paints = new List<PaintChoice>();
            if (prices.UpDown is { } bars)
            {
                paints.Add(new PaintChoice(one, -1, Loc.Get("ChartPaint_Up"), BrushOf(bars.Up.Fill.Value ?? Rgb.White)));
                paints.Add(new PaintChoice(one, -2, Loc.Get("ChartPaint_Down"), BrushOf(bars.Down.Fill.Value ?? new Rgb(0x404040))));
            }
            if (prices.HighLow is { } line)
            {
                paints.Add(new PaintChoice(one, -3, Loc.Get("ChartPaint_Lines"), BrushOf(line.Color.Value)));
            }
            paints.AddRange(data.Series.Where(s => s.Group != prices).Select(s => new PaintChoice(s.Series.Index, null, s.Name, BrushOf(chart.ColorOf(s.Group, s.Series)))));
            Paints = paints;
        }
        else if (data.Series is [var first, ..] && chart.Varies(first.Group))
        {
            Paints = [.. Enumerable.Range(0, Math.Min(MostPaints, first.Values.Count)).Where(i => first.Values[i] is not null)
                .Select(i => new PaintChoice(first.Series.Index, i, info.NameOfPoint(0, i) is { Length: > 0 } name ? name : Loc.F("Chart_Point", i + 1), BrushOf(chart.ColorOf(first.Group, first.Series, i))))];
        }
        else
        {
            Paints = [.. data.Series.Where(s => !s.Group.IsShare).Take(MostPaints).Select(s => new PaintChoice(s.Series.Index, null, s.Name, BrushOf(chart.ColorOf(s.Group, s.Series))))];
        }
    }

    private void Paint(int color)
    {
        if (PaintOf is { } p)
        {
            Change((s, d) => Editor.SetChartColor(s, d, p.Series, p.Point, color < 0 ? null : new Rgb(color)));
        }
    }

    // ---- Axes ----

    public bool HasMore
    {
        get => _more;
        set
        {
            _more = value;
            Raise();
            Raise(nameof(MoreText));
        }
    }

    public string MoreText => Loc.Get(_more ? "Check_Less" : "Chart_More");

    public bool HasAxes => Axes.Count > 0;

    public ObservableCollection<AxisItem> Axes { get; } = [];

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    private void ReadAxes(ChartInfo info)
    {
        var chart = info.Chart;
        // Around a radar chart there are names, and no words along an axis; along a surface neither.
        var web = chart.Groups[0].Kind == ChartKind.Radar || chart.Groups[0].IsSurface;
        var seen = chart.Axes.Where(a => !a.IsHidden && chart.Groups.Any(g => g.AxisIds.Contains(a.Id)) && !(web && a.Kind != AxisKind.Value)).ToList();
        // Among lying bars a line has axes of its own, which stand the other way round.
        bool Across(ChartAxis a) => chart.Groups.First(g => g.AxisIds.Contains(a.Id)) is var g && chart.AxesOf(g) is var (along, value) && (along.Kind == AxisKind.Value ? along.Id == a.Id : a.Kind == AxisKind.Value == (g.Kind == ChartKind.Bar));
        var (across, upright) = (0, 0);
        var items = seen.Select(a => (Axis: a, Heading: Loc.Get(Across(a) ? across++ == 0 ? "Chart_AxisAcross" : "Chart_AxisAcross2" : upright++ == 0 ? "Chart_AxisUp" : "Chart_AxisUp2"))).ToList();
        if (!Axes.Select(a => (a.Id, a.Heading, a.HasLimits)).SequenceEqual(items.Select(i => (i.Axis.Id, i.Heading, i.Axis.Kind == AxisKind.Value))))
        {
            Axes.Clear();
            foreach (var (a, heading) in items)
            {
                Axes.Add(new AxisItem(a.Id, heading, a.Kind == AxisKind.Value, !web));
            }
        }
        string Written(double? v) => v?.ToString("G12", Book.Book.Culture) ?? "";
        foreach (var (item, (a, _)) in Axes.Zip(items))
        {
            item.Read(info.TitleOf(a), Written(a.Min), Written(a.Max));
        }
    }

    private void CommitAxes()
    {
        if (_of is not { } o || _info is null)
        {
            return;
        }
        double? Limit(string text)
        {
            if (text.Trim().Length == 0)
            {
                return null;
            }
            return InputParser.TryNumber(text, Book.Book.Culture, Book.Book.Date1904, out var n) ? n : throw new EditRefusedException("refused.chartNumber", text.Trim());
        }
        string? problem = null;
        var changed = false;
        _busy = true;
        foreach (var a in Axes)
        {
            try
            {
                if (a.TitleText.Trim() != a.Kept.Title.Trim())
                {
                    Editor.SetChartAxisTitle(o.Sheet, _info.Drawing, a.Id, a.TitleText);
                    a.Read(a.TitleText, a.Kept.Min, a.Kept.Max);
                    changed = true;
                }
                if ((a.Min.Trim(), a.Max.Trim()) != (a.Kept.Min, a.Kept.Max))
                {
                    Editor.SetChartLimits(o.Sheet, _info.Drawing, a.Id, Limit(a.Min), Limit(a.Max));
                    a.Read(a.Kept.Title, a.Min, a.Max);
                    changed = true;
                }
            }
            catch (EditRefusedException e)
            {
                // What was typed stays in the field, to be put right.
                problem = Loc.F(e.Key, e.Args);
            }
        }
        _busy = false;
        Problem = problem;
        if (changed)
        {
            Read();
        }
    }

    // ---- Other cells ----

    public override bool IsPicking => _picking is not null;

    public override void EndPicking(bool keep) => StopPicking(keep);

    public override string SourceText => IsPicking ? _picked is { } p ? AddressOf(p) : Problem ?? "" : Source is { } s ? AddressOf(s) : Loc.Get("Chart_ManyPlaces");

    protected override void Pick()
    {
        if (IsPicking)
        {
            StopPicking(true);
            return;
        }
        if (!Book.FinishTyping() || _of is not { } o)
        {
            return;
        }
        var from = Source?.Sheet ?? (o.Sheet.IsWorksheet ? o.Sheet : Book.Book.Sheets.FirstOrDefault(s => s is { IsWorksheet: true, State: SheetState.Visible }));
        if (from is null)
        {
            return;
        }
        // From here on clicking cells does not take the chart away from the panel.
        _picking = (o.Sheet, from, []);
        Book.Show(from);
        Book.ChoosePicture(null);
        if (Source is { } source)
        {
            RulesPanel.Select(Book, source.AllAreas);
        }
        _picking = (o.Sheet, from, [.. Book.Place.Areas]);
        _picked = Source;
        RaiseAll();
        Book.SheetView.Arrange();
        Book.SheetView.FocusSheet();
    }

    private void StopPicking(bool take, bool closing = false)
    {
        if (_picking is not { } p)
        {
            return;
        }
        var picked = _picked;
        if (take && picked is null)
        {
            // Nothing that could be drawn is selected; the reason stands beside the button.
            return;
        }
        (_picking, _picked) = (null, null);
        Problem = null;
        if (Book.Book.Sheets.Contains(p.Home))
        {
            Book.Show(p.Home);
            if (_info is not null && p.Home.IsWorksheet)
            {
                Book.ChoosePicture(_info);
            }
        }
        if (closing)
        {
            return;
        }
        if (take && picked != Source)
        {
            Take(picked!);
        }
        else
        {
            Follow();
        }
        Book.SheetView.Arrange();
        Book.RevealPicture();
    }

    public override void PlaceChanged()
    {
        if (_picking is not { } p || !Book.IsWorksheet || p.Areas.Count == 0)
        {
            return;
        }
        if (Book.Sheet == p.Sheet && Book.Place.Areas.SequenceEqual(p.Areas))
        {
            (_picked, Problem) = (Source, null);
        }
        else
        {
            try
            {
                (_picked, Problem) = (Editor.ChartSourceFor(Book.Sheet, Book.Place.Areas), null);
            }
            catch (EditRefusedException e)
            {
                (_picked, Problem) = (null, Loc.F(e.Key, e.Args));
            }
        }
        Raise(nameof(SourceText));
    }

    public override void LanguageChanged()
    {
        Axes.Clear();
        ForgetSeries();
        Read();
        base.LanguageChanged();
    }
}

/// <summary>A small picture of a chart.</summary>
public sealed class ChartSample : FrameworkElement
{
    public static readonly DependencyProperty SampleProperty = DependencyProperty.Register(nameof(Sample), typeof(ChartInfo), typeof(ChartSample), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ChartSample()
    {
        (Width, Height) = (104, 66);
        SnapsToDevicePixels = true;
        Loaded += (_, _) => Appearance.Changed += InvalidateVisual;
        Unloaded += (_, _) => Appearance.Changed -= InvalidateVisual;
    }

    public ChartInfo? Sample { get => (ChartInfo?)GetValue(SampleProperty); set => SetValue(SampleProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var all = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(Appearance.Brush("MxSheetBrush"), null, all);
        if (Sample is { } sample && all is { Width: > 12, Height: > 12 })
        {
            var painter = new ChartPainter(new TextMaker(dpi.PixelsPerDip, FontWeights.Normal), Appearance.ColorOf("MxSheetBrush"), Appearance.ColorOf("MxSheetTextBrush"), Appearance.IsDark);
            painter.Draw(dc, sample, Rect.Inflate(all, -4, -4), 0.55, 1 / dpi.DpiScaleX);
        }
        dc.DrawRectangle(null, new Pen(Appearance.Brush("MxBorderBrush"), 1), new Rect(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1)));
    }
}
