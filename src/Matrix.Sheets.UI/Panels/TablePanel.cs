// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>What a small picture of a table shows.</summary>
public sealed record TableSampleLook(TableStyle? Style, TableDress Dress);

/// <summary>One of the looks a table can have: a kind (striped, dark…) or a colour.</summary>
public sealed class TableChoice(int number, string? style = null) : ObservableObject
{
    private TableSampleLook? _sample;
    private string _text = "";

    public int Number { get; } = number;

    /// <summary>The name of a style that is not one of the kinds with seven colours: the file's own, or a rare one.</summary>
    public string? Style { get; } = style;

    public string Text { get => _text; set => Set(ref _text, value); }

    public TableSampleLook? Sample { get => _sample; set => Set(ref _sample, value); }

    public override string ToString() => Text;
}

/// <summary>
/// The table the active cell is in: its name, look and totals. Where there is none, one can be made of the list around
/// the cell. Excel has sixty looks side by side; here one chooses a kind and then a colour, which is fifteen pictures.
/// </summary>
public sealed class TablePanel : PanelViewModel
{
    public override bool IsEntered => true;

    private const int Colors = 7;

    /// <summary>The kinds, the most useful ones first, each with the name of its first colour.</summary>
    private static readonly (string Key, string Stem, int First)[] Kinds =
    [
        ("Striped", "TableStyleMedium", 1), ("Pale", "TableStyleLight", 1), ("Full", "TableStyleMedium", 8), ("Grid", "TableStyleLight", 15), ("Lines", "TableStyleLight", 8), ("Gray", "TableStyleMedium", 15), ("Block", "TableStyleMedium", 22), ("Dark", "TableStyleDark", 1),
    ];

    private const int NoStyle = -1;

    private readonly Action _changed;
    private string? _part;
    private string _name = "";
    private string? _problem;
    private bool? _header;
    private long _dressed = -1;
    private bool _reading;
    private int _color = 1;

    public TablePanel(WorkbookViewModel book)
        : base(book, "Table_Title")
    {
        MakeCommand = new RelayCommand(Make, () => CanMake);
        RenameCommand = new RelayCommand(Rename, () => IsRenamed);
        AddRowCommand = new RelayCommand(() =>
        {
            if (book.AddTableRow())
            {
                book.BackToSheet();
            }
        }, () => Table is not null);
        ResizeCommand = new RelayCommand(Resize, () => Table is { } t && Resized(t) is not null);
        PlainCommand = new RelayCommand(MakePlain, () => Table is not null);
        // Undo and redo can change the look with the selection staying where it is.
        _changed = Read;
        book.ContentChanged += _changed;
        Read();
    }

    public override void Closed() => Book.ContentChanged -= _changed;

    public ICommand MakeCommand { get; }

    public ICommand RenameCommand { get; }

    public ICommand AddRowCommand { get; }

    public ICommand ResizeCommand { get; }

    public ICommand PlainCommand { get; }

    public override ICommand? DefaultCommand => Table is null ? MakeCommand : IsRenamed ? RenameCommand : null;

    public override bool StartsAtTop => true;

    public TableInfo? Table => Book.CurrentTable;

    public bool IsTable => Table is not null;

    public override void PlaceChanged() => Read();

    public override void LanguageChanged()
    {
        _part = null;
        KindChoices.Clear();
        ColorChoices.Clear();
        Read();
        RaiseAll();
    }

    /// <summary>Takes over what is true for the table now. The choices stay the same objects, so the keyboard stays where it is.</summary>
    private void Read()
    {
        if (_reading)
        {
            return;
        }
        _reading = true;
        var t = Table;
        if (t?.Part != _part || t is not null && !IsRenamed)
        {
            _name = t?.Name ?? "";
            Problem = null;
        }
        if (t?.Part != _part)
        {
            // Looks tried on another table are another step.
            _dressed = -1;
        }
        _part = t?.Part;
        if (t is not null)
        {
            ReadLooks(t);
        }
        else if (Book.IsWorksheet && Editor.TableAreaFor(Book.Sheet, Book.Place.Area) is var area && area != Area)
        {
            (Area, _header) = (area, null);
        }
        _reading = false;
        RaiseAll();
    }

    // ---- Making one ----

    /// <summary>The list the table would be made of, looked for once after every change.</summary>
    private Area Area { get; set; }

    public bool CanMake => Book.IsWorksheet && !IsTable && (!Area.IsSingle || !Book.Sheet.ValueAt(Area.Row1, Area.Col1).IsEmpty);

    public bool HasNoList => !IsTable && !CanMake;

    public string AreaText => Loc.F("Table_Of", A1.Range(Area));

    /// <summary>The first row holds the names of the columns.</summary>
    public bool Header
    {
        get => _header ?? CanMake && (Editor.LooksLikeHeader(Book.Sheet, Area) || OnlyTextsAbove());
        set
        {
            _header = value;
            Raise();
        }
    }

    /// <summary>With texts everywhere nothing tells whether the first row is one of names; mostly it is.</summary>
    private bool OnlyTextsAbove() => Area.Rows > 1 && Enumerable.Range(Area.Col1, Math.Min(Area.Cols, 200)).All(c => Book.Sheet.ValueAt(Area.Row1, c).IsText);

    private void Make()
    {
        var header = Header;
        if (Book.DoInTable(() => Editor.MakeTable(Book.Sheet, Book.Place.Area, header)))
        {
            Book.SayTableMade();
            Book.BackToSheet();
        }
        Read();
    }

    // ---- Name ----

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value))
            {
                Problem = null;
                Raise(nameof(IsRenamed));
                Raise(nameof(DefaultCommand));
            }
        }
    }

    public bool IsRenamed => Table is { } t && t.Part == _part && _name.Trim() != t.Name;

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    private void Rename()
    {
        if (Table is not { } t || !Book.FinishTyping())
        {
            return;
        }
        try
        {
            Editor.RenameTable(t, _name);
        }
        catch (EditRefusedException e)
        {
            Problem = Loc.F(e.Key, e.Args);
            return;
        }
        _name = Table?.Name ?? "";
        Read();
    }

    // ---- Look ----

    public ObservableCollection<TableChoice> KindChoices { get; } = [];

    public ObservableCollection<TableChoice> ColorChoices { get; } = [];

    private TableChoice? _kind;
    private TableChoice? _tone;

    public TableChoice? Kind
    {
        get => _kind;
        set
        {
            if (value is not null && Set(ref _kind, value) && !_reading)
            {
                Dress(d => d with { Style = StyleOf(value, _color) });
            }
        }
    }

    public TableChoice? Tone
    {
        get => _tone;
        set
        {
            if (value is not null && Set(ref _tone, value) && !_reading && _kind is { } kind)
            {
                _color = value.Number;
                Dress(d => d with { Style = StyleOf(kind, _color) });
            }
        }
    }

    /// <summary>The file's own styles, and a table without one, come in no other colours.</summary>
    public bool HasColors => _kind is { Style: null, Number: >= 0 };

    private static string? StyleOf(TableChoice kind, int color) => kind.Style ?? (kind.Number == NoStyle ? null : Kinds[kind.Number].Stem + (Kinds[kind.Number].First + color));

    private void ReadLooks(TableInfo t)
    {
        var styles = Book.Book.Styles;
        var dress = TableDress.Of(t);
        var kind = Array.FindIndex(Kinds, k => t.StyleName is { } name && name.StartsWith(k.Stem, StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(k.Stem.Length), out var n) && n >= k.First && n < k.First + Colors);
        if (kind >= 0)
        {
            _color = int.Parse(t.StyleName.AsSpan(Kinds[kind].Stem.Length), System.Globalization.CultureInfo.InvariantCulture) - Kinds[kind].First;
        }
        // Styles of the file come after the usual ones, and the one the table has now is always there.
        var own = styles.OwnTableStyles.ToList();
        if (kind < 0 && t.StyleName is { } rare && styles.TableStyle(rare) is not null && !own.Contains(rare, StringComparer.OrdinalIgnoreCase))
        {
            own.Add(rare);
        }
        var wanted = Enumerable.Range(0, Kinds.Length).Select(i => (Number: i, Style: (string?)null)).Concat(own.Select(s => (Number: Kinds.Length, Style: (string?)s))).Append((Number: NoStyle, Style: null)).ToList();
        if (!wanted.SequenceEqual(KindChoices.Select(k => (k.Number, k.Style))))
        {
            KindChoices.Clear();
            wanted.ForEach(w => KindChoices.Add(new TableChoice(w.Number, w.Style)));
        }
        if (ColorChoices.Count == 0)
        {
            for (var i = 0; i < Colors; i++)
            {
                ColorChoices.Add(new TableChoice(i));
            }
        }
        foreach (var k in KindChoices)
        {
            k.Text = k.Style is { } name ? Said(name) : Loc.Get("TableKind_" + (k.Number == NoStyle ? "None" : Kinds[k.Number].Key));
            k.Sample = new TableSampleLook(styles.TableStyle(StyleOf(k, _color)), dress);
        }
        _kind = KindChoices.FirstOrDefault(k => kind >= 0 ? k.Number == kind : k.Style is { } name ? string.Equals(name, t.StyleName, StringComparison.OrdinalIgnoreCase) : k.Number == NoStyle && styles.TableStyle(t.StyleName) is null);
        foreach (var c in ColorChoices)
        {
            c.Text = Swatches.Nearest(BuiltInTableStyles.Tone(c.Number, styles.Colors));
            c.Sample = new TableSampleLook(_kind is { Style: null, Number: >= 0 } ? styles.TableStyle(StyleOf(_kind, c.Number)) : null, dress);
        }
        // Several blues: the lighter one is called so, and further ones are numbered.
        foreach (var same in ColorChoices.GroupBy(c => c.Text).Where(g => g.Count() > 1).ToList())
        {
            var lightest = same.OrderByDescending(c => BuiltInTableStyles.Tone(c.Number, styles.Colors) is var t ? (2 * t.R) + (5 * t.G) + t.B : 0).ToList();
            lightest[0].Text = Loc.F("Shade_Light", same.Key);
            for (var i = 1; i < lightest.Count - 1; i++)
            {
                lightest[i].Text = $"{same.Key} {i + 1}";
            }
        }
        _tone = ColorChoices[_color];
    }

    /// <summary>A style by its own name; Excel's rare ones by what they are.</summary>
    private static string Said(string style) => style.StartsWith("TableStyle", StringComparison.OrdinalIgnoreCase) ? Loc.Get("TableKind_Other") : style;

    /// <summary>
    /// Changes the look. Going along the pictures with the arrow keys tries one after the other, and undoing takes back
    /// all of that at once.
    /// </summary>
    private void Dress(Func<TableDress, TableDress> change)
    {
        if (Table is not { } t)
        {
            return;
        }
        var history = Book.Book.History;
        if (history.Position == _dressed && history.IsDirty && history.CanUndo && !history.CanRedo)
        {
            _dressed = Book.Do(() => history.Extend(() => Editor.SetTableDress(t, change(TableDress.Of(t))))) ? history.Position : -1;
        }
        else if (Book.Do(() => Editor.SetTableDress(t, change(TableDress.Of(t)))))
        {
            _dressed = history.UndoName == "undo.tableStyle" ? history.Position : -1;
        }
        Read();
    }

    public bool RowStripes { get => Table?.RowStripes == true; set => Dress(d => d with { RowStripes = value }); }

    public bool ColumnStripes { get => Table?.ColumnStripes == true; set => Dress(d => d with { ColumnStripes = value }); }

    public bool FirstColumn { get => Table?.FirstColumn == true; set => Dress(d => d with { FirstColumn = value }); }

    public bool LastColumn { get => Table?.LastColumn == true; set => Dress(d => d with { LastColumn = value }); }

    /// <summary>Buttons in the header to filter and sort with.</summary>
    public bool FilterButtons
    {
        get => Table?.Filter is not null;
        set
        {
            if (Table is { } t && value != FilterButtons)
            {
                Book.DoInTable(() => Editor.ToggleFilter(Book.Sheet, t.Area));
            }
            Read();
        }
    }

    // ---- Totals ----

    public bool TotalsRow
    {
        get => Table?.TotalsRows > 0;
        set
        {
            if (Table is { } t)
            {
                Book.DoInTable(() => Editor.SetTotalsRow(t, value));
            }
            Read();
        }
    }

    private int Column => Table is { } t ? Math.Clamp(Book.Place.Active.Col - t.Area.Col1, 0, t.Columns.Count - 1) : 0;

    public string TotalOf => Table is { } t ? Loc.F("Table_TotalOf", t.Columns[Column].ReplaceLineEndings(" ")) : "";

    public IReadOnlyList<Option<TotalKind>> Totals => [.. from k in Enum.GetValues<TotalKind>() where k != TotalKind.Custom || Table is { } t && Editor.TotalOf(t, Column) == k select new Option<TotalKind>(k, Loc.Get("Total_" + k))];

    public Option<TotalKind>? Total
    {
        get => Table is { } t ? Totals.First(o => o.Value == Editor.TotalOf(t, Column)) : null;
        set
        {
            // The list tells of its own changes, too: only a choice that is another one counts.
            if (!_reading && value is not null && Table is { TotalsRows: > 0 } t && value.Value != Editor.TotalOf(t, Column) && value.Value != TotalKind.Custom)
            {
                Book.DoInTable(() => Editor.SetTotal(t, Column, value.Value));
                Read();
            }
        }
    }

    // ---- Size, and back to a plain list ----

    /// <summary>What the table would be when it took over the selection; null when that makes no sense.</summary>
    private Area? Resized(TableInfo t) => Book.Place.Area is { IsSingle: false, IsWholeCols: false, IsWholeRows: false } a && a != t.Area && a.Row1 == t.Area.Row1 && a.Rows > t.HeaderRows && a.Overlaps(t.Area) ? a : null;

    public bool CanResize => Table is { } t && Resized(t) is not null;

    public string ResizeText => Table is { } t && Resized(t) is { } a ? Loc.F("Table_ResizeTo", A1.Range(a)) : "";

    private void Resize()
    {
        if (Table is { } t && Resized(t) is { } a)
        {
            Book.DoInTable(() => Editor.ResizeTable(t, a));
            Read();
        }
    }

    public string Where => Table is { } t ? A1.Range(t.Area) : "";

    private void MakePlain()
    {
        if (Table is { } t && Book.Do(() => Editor.MakePlain(t, keepLook: true)))
        {
            Book.Shell.ShowToast(Loc.Get("Table_PlainDone"));
            Book.BackToSheet();
        }
        Read();
    }
}

/// <summary>A small picture of a table in a style: header, stripes, lines for the texts.</summary>
public sealed class TableSample : FrameworkElement
{
    private const int Rows = 5;
    private const int Cols = 4;

    public static readonly DependencyProperty SampleProperty = DependencyProperty.Register(nameof(Sample), typeof(TableSampleLook), typeof(TableSample), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public TableSample()
    {
        (Width, Height) = (88, 60);
        SnapsToDevicePixels = true;
        Loaded += (_, _) => Appearance.Changed += InvalidateVisual;
        Unloaded += (_, _) => Appearance.Changed -= InvalidateVisual;
    }

    public TableSampleLook? Sample { get => (TableSampleLook?)GetValue(SampleProperty); set => SetValue(SampleProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var pixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
        var paper = Appearance.ColorOf("MxSheetBrush");
        var painter = new CellPainter(new TextMaker(VisualTreeHelper.GetDpi(this).PixelsPerDip, FontWeights.Normal), paper, Appearance.ColorOf("MxSheetTextBrush"), Appearance.IsDark);
        dc.DrawRectangle(painter.Brush(paper), null, new Rect(0, 0, ActualWidth, ActualHeight));
        const double Margin = 5;
        double width = Math.Round((ActualWidth - (2 * Margin)) / Cols / pixel) * pixel, height = Math.Round((ActualHeight - (2 * Margin)) / Rows / pixel) * pixel;
        if (Sample is not { } sample || width <= 0 || height <= 0)
        {
            return;
        }
        var d = sample.Dress;
        var looks = sample.Style is { } style ? TableLooks.Sample(style, Rows, Cols, d.RowStripes, d.ColumnStripes, d.FirstColumn, d.LastColumn) : null;
        var cells = new CellStyle[Rows, Cols];
        for (var r = 0; r < Rows; r++)
        {
            for (var c = 0; c < Cols; c++)
            {
                var s = cells[r, c] = looks?[r, c] is { } look ? new CellStyle().Over(look) : new CellStyle();
                var cell = new Rect(Margin + (c * width), Margin + (r * height), width, height);
                if (painter.Fill(s) is { } fill)
                {
                    dc.DrawRectangle(painter.Brush(fill), null, cell);
                }
                var thick = s.Bold ? 3 : 1.6;
                dc.DrawRectangle(painter.Brush(painter.Ink(s.Color, s)), null, new Rect(cell.X + (width * 0.22), cell.Y + ((height - thick) / 2), width * 0.56, thick));
            }
        }
        for (var r = 0; r < Rows; r++)
        {
            for (var c = 0; c < Cols; c++)
            {
                double x = Margin + (c * width), y = Margin + (r * height);
                var s = cells[r, c];
                painter.Line(dc, s.Top, new Point(x, y), new Point(x + width, y), pixel, 1);
                painter.Line(dc, s.Bottom, new Point(x, y + height), new Point(x + width, y + height), pixel, 1);
                painter.Line(dc, s.Left, new Point(x, y), new Point(x, y + height), pixel, 1);
                painter.Line(dc, s.Right, new Point(x + width, y), new Point(x + width, y + height), pixel, 1);
            }
        }
        dc.DrawRectangle(null, new Pen(Appearance.Brush("MxBorderBrush"), 1), new Rect(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1)));
    }
}
