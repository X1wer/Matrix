// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A kind of small chart, with a picture of the user's own numbers.</summary>
public sealed class SparkChoice(SparkKind kind) : ObservableObject
{
    private (SparkGroup, SparkValues)? _sample;

    public SparkKind Kind { get; } = kind;

    public string Text => Loc.Get("Spark_" + Kind);

    public (SparkGroup Look, SparkValues Values)? Sample { get => _sample; set => Set(ref _sample, value); }

    public void Rename() => Raise(nameof(Text));

    public override string ToString() => Text;
}

/// <summary>
/// Small charts in cells. Where the active cell has one, its look is changed at once; otherwise new ones are made of the selected
/// numbers, one for every row or column, in the free cells beside or below them.
/// </summary>
public sealed class SparkPanel : PanelViewModel, IPicksCells
{
    /// <summary>What was chosen last; the next ones begin with it.</summary>
    private static SparkLook _last = new(SparkKind.Line);

    private Area? _source;
    private string? _problem;
    private bool _byRow = true;
    private bool _picking;
    private (Sheet Sheet, Area Area)? _for;

    public SparkPanel(WorkbookViewModel book)
        : base(book, "Spark_Title")
    {
        MakeCommand = new RelayCommand(Make, () => Target is not null);
        DeleteCommand = new RelayCommand(() => Book.Do(() => Editor.DeleteSparks(Book.Sheet, Book.Place.Areas)), () => IsEditing);
        PaintCommand = new RelayCommand(c => Look = Look with { Color = (int)c! < 0 ? null : new Rgb((int)c) });
        PickCommand = new RelayCommand(Pick);
        Read();
    }

    public ICommand MakeCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand PaintCommand { get; }

    public ICommand PickCommand { get; }

    public override ICommand? DefaultCommand => IsEditing ? null : MakeCommand;

    public override bool StartsAtTop => true;

    // ---- What it is about ----

    private Spark? Current => Book.IsWorksheet && Editor.Owner(Book.Sheet, Book.Place.Active) is var at ? Book.Sheet.Sparks.At(at.Row, at.Col) : null;

    /// <summary>The active cell has a small chart: this is about it and those made together with it.</summary>
    public bool IsEditing => Current is not null;

    public bool IsNew => !IsEditing;

    public override string Title => Loc.Get(IsEditing ? "Spark_Title" : "Spark_NewTitle");

    public bool HasSource => _source is not null;

    public bool HasNewSource => IsNew && Problem is null;

    public string? Problem
    {
        get => _problem;
        private set
        {
            if (Set(ref _problem, value))
            {
                Raise(nameof(HasNewSource));
            }
        }
    }

    /// <summary>The numbers it shows, or would show.</summary>
    public string SourceText => Current is { } s ? Plain(s.Source) : _source is { } a ? A1.Range(a) : Problem ?? "";

    /// <summary>An address as people write it: without the marks of fixed places, and without the name of the sheet one is on.</summary>
    private string Plain(string source)
    {
        var own = Printer.SheetPrefix(new SheetSpec(Book.Sheet.Name));
        return (source.StartsWith(own, StringComparison.OrdinalIgnoreCase) ? source[own.Length..] : source).Replace("$", "", StringComparison.Ordinal);
    }

    // ---- Which cells ----

    public bool IsPicking => _picking;

    public string PickHint => Loc.Get("Spark_Picking");

    public string PickText => Loc.Get(_picking ? "Check_PickDone" : "Chart_Pick");

    public string Picked => SourceText;

    public void EndPicking(bool keep)
    {
        if (_picking)
        {
            Pick();
        }
    }

    /// <summary>The panel follows the selection anyway; this only brings the sheet to the front where the panel covers it.</summary>
    private void Pick()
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
            Book.ChoosePicture(null);
            Book.SheetView.UpdateLayout();
            Book.SheetView.Grid.BringIntoView(Book.Place.Areas[0].Row1, Book.Place.Areas[0].Col1);
            Book.SheetView.FocusSheet();
        }
    }

    // ---- Where to ----

    /// <summary>One for every row; otherwise one for every column.</summary>
    public bool ByRow
    {
        get => _byRow;
        set
        {
            if (_byRow != value)
            {
                _byRow = value;
                Show();
            }
        }
    }

    public bool ByColumn { get => !_byRow; set => ByRow = !value; }

    private Area? PlaceFor(bool byRow)
    {
        try
        {
            return _source is { } s ? Editor.SparkPlaceFor(Book.Sheet, s, byRow) : null;
        }
        catch (EditRefusedException)
        {
            return null;
        }
    }

    private Area? Target => IsNew ? PlaceFor(_byRow) : null;

    public string BesideText => Loc.F("Spark_Beside", PlaceFor(true) is { } a ? A1.Range(a) : "–");

    public string BelowText => Loc.F("Spark_Below", PlaceFor(false) is { } a ? A1.Range(a) : "–");

    // ---- What it looks like ----

    private SparkLook Look
    {
        get => Current is { } s ? SparkLook.Of(s.Group, Book.Book.Styles.Colors) : _last;
        set
        {
            if (value == Look)
            {
                return;
            }
            _last = value;
            if (IsEditing)
            {
                Book.Do(() => Editor.ChangeSparks(Book.Sheet, [Area.Of(Book.Place.Active.Row, Book.Place.Active.Col)], value));
            }
            Show();
        }
    }

    public IReadOnlyList<SparkChoice> Kinds { get; } = [.. Enum.GetValues<SparkKind>().Select(k => new SparkChoice(k))];

    public SparkChoice? Kind
    {
        get => Kinds.First(k => k.Kind == Look.Kind);
        set
        {
            if (value is not null)
            {
                Look = Look with { Kind = value.Kind };
            }
        }
    }

    public string Use => Loc.Get("SparkUse_" + Look.Kind);

    /// <summary>The largest and the smallest value stand out.</summary>
    public bool HighLow { get => Look is { High: true, Low: true }; set => Look = Look with { High = value, Low = value }; }

    public bool Negative { get => Look.Negative; set => Look = Look with { Negative = value }; }

    public bool Dots { get => Look.Dots; set => Look = Look with { Dots = value }; }

    public bool SameScale { get => Look.SameScale; set => Look = Look with { SameScale = value }; }

    public bool IsLine => Look.Kind == SparkKind.Line;

    /// <summary>Gains and losses are all of one size.</summary>
    public bool HasScale => Look.Kind != SparkKind.WinLoss;

    // ---- Reading ----

    private void Read()
    {
        _for = (Book.Sheet, Book.Place.Area);
        _source = null;
        Problem = null;
        if (IsNew)
        {
            try
            {
                _source = Editor.SparkSourceFor(Book.Sheet, Book.Place.Area);
                // A single row of numbers has one of them beside it, a single column one below it.
                _byRow = _source is not { Cols: 1, Rows: > 1 };
            }
            catch (EditRefusedException e)
            {
                Problem = Loc.F(e.Key, e.Args);
            }
        }
        Show();
    }

    private void Show()
    {
        var look = Look;
        List<double?> values = [];
        if (Current is { } spark)
        {
            values = [.. Book.Sheet.Sparks.ValuesOf(spark)?.Values ?? []];
        }
        else if (_source is { } s)
        {
            var first = _byRow ? s with { Row2 = s.Row1 } : s with { Col2 = s.Col1 };
            values = [.. from r in Enumerable.Range(first.Row1, Math.Min(first.Rows, 60)) from c in Enumerable.Range(first.Col1, Math.Min(first.Cols, 60)) select Book.Sheet.ValueAt(r, c) is { IsNumber: true } v ? v.Number : (double?)null];
        }
        foreach (var k in Kinds)
        {
            k.Sample = values.Exists(v => v is not null) ? ((look with { Kind = k.Kind }).Group(Book.Book.Styles.Colors), new SparkValues(values, [], values.Min() ?? 0, values.Max() ?? 0)) : null;
        }
        RaiseAll();
    }

    public override void PlaceChanged()
    {
        if (_for != (Book.Sheet, Book.Place.Area))
        {
            Read();
        }
    }

    public override void ContentChanged() => Read();

    public override void SheetChanged() => Read();

    public override void LanguageChanged()
    {
        foreach (var k in Kinds)
        {
            k.Rename();
        }
        Read();
        base.LanguageChanged();
    }

    private void Make()
    {
        if (_source is not { } source || Target is not { } target)
        {
            return;
        }
        var (sheet, look) = (Book.Sheet, Look);
        if (Book.Do(() => Editor.AddSparks(sheet, sheet, source, target, look)))
        {
            _picking = false;
            // The panel is about the new ones from now on.
            Book.Place.Select(target);
            Book.Shell.ShowToast(Loc.F("Spark_Made", A1.Range(target)));
        }
    }
}

/// <summary>A small picture of a small chart.</summary>
public sealed class SparkSample : FrameworkElement
{
    public static readonly DependencyProperty SampleProperty = DependencyProperty.Register(nameof(Sample), typeof(object), typeof(SparkSample), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public SparkSample()
    {
        (Width, Height) = (104, 40);
        SnapsToDevicePixels = true;
        Loaded += (_, _) => Appearance.Changed += InvalidateVisual;
        Unloaded += (_, _) => Appearance.Changed -= InvalidateVisual;
    }

    public object? Sample { get => GetValue(SampleProperty); set => SetValue(SampleProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var all = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(Appearance.Brush("MxSheetBrush"), null, all);
        if (Sample is ValueTuple<SparkGroup, SparkValues> { Item1: var look, Item2: var values } && all is { Width: > 12, Height: > 12 })
        {
            var painter = new ChartPainter(new TextMaker(dpi.PixelsPerDip, FontWeights.Normal), Appearance.ColorOf("MxSheetBrush"), Appearance.ColorOf("MxSheetTextBrush"), Appearance.IsDark);
            painter.DrawSpark(dc, look, values, Rect.Inflate(all, -6, -5), null, 1.1, 1 / dpi.DpiScaleX);
        }
        dc.DrawRectangle(null, new Pen(Appearance.Brush("MxBorderBrush"), 1), new Rect(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1)));
    }
}
