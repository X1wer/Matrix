// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Printing;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Common.Files;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;
using Matrix.Shell.Pdf;

namespace Matrix.Sheets.UI.Printing;

/// <summary>How large the sheet comes out on paper.</summary>
public enum PrintFit { Normal, Width, Page, Pages, Custom }

public enum PrintMargins { Normal, Narrow, Wide, Own }

public enum PrintWhat { Sheet, Selection, Book }

/// <summary>One of the sheets when the whole workbook is printed.</summary>
public sealed class SheetChoice(Sheet sheet, bool isChosen, Action changed) : ObservableObject
{
    private bool _isChosen = isChosen;

    public Sheet Sheet => sheet;

    public string Name => sheet.Name;

    public bool IsChosen
    {
        get => _isChosen;
        set
        {
            if (Set(ref _isChosen, value))
            {
                changed();
            }
        }
    }

    public override string ToString() => Name;
}

/// <summary>One of the six places for words above and below a page.</summary>
public sealed class EndField(PrintViewModel page, bool isFooter, int part) : ObservableObject
{
    public string Label => Loc.Get($"Ends_{(isFooter ? "Footer" : "Header")}{part}");

    public string Text
    {
        get => page.EndText(isFooter, part);
        set => page.SetEnd(isFooter, part, value);
    }

    internal void Changed() => Raise(nameof(Text));
}

/// <summary>One printed page on the screen, as large as there is room for.</summary>
public sealed class PagePreview : FrameworkElement
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(nameof(Page), typeof(System.Windows.Documents.DocumentPage), typeof(PagePreview), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, (d, e) => ((PagePreview)d).Take((System.Windows.Documents.DocumentPage?)e.NewValue)));

    private readonly ContainerVisual _holder = new();

    public PagePreview() => AddVisualChild(_holder);

    public System.Windows.Documents.DocumentPage? Page { get => (System.Windows.Documents.DocumentPage?)GetValue(PageProperty); set => SetValue(PageProperty, value); }

    private void Take(System.Windows.Documents.DocumentPage? page)
    {
        _holder.Children.Clear();
        if (page?.Visual is { } v)
        {
            _holder.Children.Add(v);
        }
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _holder;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Page is not { } p || p == System.Windows.Documents.DocumentPage.Missing)
        {
            return default;
        }
        double w = double.IsInfinity(availableSize.Width) ? p.Size.Width : availableSize.Width, h = double.IsInfinity(availableSize.Height) ? p.Size.Height : availableSize.Height;
        var scale = Math.Min(w / p.Size.Width, h / p.Size.Height);
        _holder.Transform = new ScaleTransform(scale, scale);
        return new Size(p.Size.Width * scale, p.Size.Height * scale);
    }
}

/// <summary>The page with the printing settings and a view of the pages.</summary>
public sealed class PrintViewModel : ObservableObject
{
    private readonly WorkbookViewModel _book;
    private readonly Sheet _sheet;
    private readonly DateTime _now = DateTime.Now;
    private readonly Dictionary<Sheet, PrintExtent> _extents = [];
    private readonly Dictionary<Sheet, (PageSettings Page, PrintWhat What, SheetPages Pages)> _known = [];

    /// <summary>For sheets that consist of a chart: such sheets are kept as they are, so what is set here is good for this once.</summary>
    private readonly Dictionary<Sheet, PageSettings> _own = [];
    private BookPages _pages = null!;
    private int _shown;
    private PrintWhat _what;
    private bool _forAll = true;
    private bool _isEndsOpen;
    private string _scaleText = "";
    private string? _endsWrong;

    public PrintViewModel(WorkbookViewModel book)
    {
        _book = book;
        RelayCommand.MadeFor(book.Shell);
        _sheet = book.Sheet;
        Sheets = [.. _sheet.Book.Sheets.Where(s => s.State == SheetState.Visible && (s.IsWorksheet || book.PicturesOf(s).Any(p => p.Chart is not null))).Select(s => new SheetChoice(s, !book.IsTogether || book.Editor.Together.Contains(s), Recount))];
        // Sheets that are worked on together are printed together, unless something else is chosen here.
        _what = book.IsTogether ? PrintWhat.Book : PrintWhat.Sheet;
        Ends = [.. new[] { false, true }.SelectMany(f => Enumerable.Range(0, 3).Select(i => new EndField(this, f, i)))];
        (HeaderEnds, FooterEnds) = ([.. Ends.Take(3)], [.. Ends.Skip(3)]);
        NextCommand = new RelayCommand(() => Shown++, () => Shown < _pages.PageCount - 1);
        PreviousCommand = new RelayCommand(() => Shown--, () => Shown > 0);
        PrintCommand = new RelayCommand(Print, () => _pages.PageCount > 0);
        PdfCommand = new AsyncCommand(_ => SavePdfAsync(), _ => _pages.PageCount > 0);
        ClearBreaksCommand = new RelayCommand(ClearBreaks);
        SameEndsCommand = new RelayCommand(() => Change((_, p) => p with { OtherFirst = false, OtherEven = false }));
        Recount();
    }

    public ICommand NextCommand { get; }

    public ICommand PreviousCommand { get; }

    public ICommand PrintCommand { get; }

    public ICommand PdfCommand { get; }

    public ICommand ClearBreaksCommand { get; }

    public ICommand SameEndsCommand { get; }

    public BookPages Pages => _pages;

    /// <summary>The sheet whose page is seen: what is set is shown as it is there.</summary>
    private Sheet Current => _what == PrintWhat.Book && _pages is { PageCount: > 0 } ? _pages.At(_shown).Part.Sheet : _what == PrintWhat.Book ? Chosen.FirstOrDefault() ?? _sheet : _sheet;

    private PageSettings Page => SettingsOf(Current);

    private PageSettings SettingsOf(Sheet sheet) => _own.GetValueOrDefault(sheet) ?? PageSettings.Of(sheet);

    private IReadOnlyList<Sheet> Chosen => [.. Sheets.Where(s => s.IsChosen).Select(s => s.Sheet)];

    private IReadOnlyList<Sheet> Printed => _what == PrintWhat.Book ? Chosen : [_sheet];

    /// <summary>It has cells; much of what can be set is only about them.</summary>
    public bool IsWorksheet => Current.IsWorksheet;

    /// <summary>The settings are kept in the workbook, so the file prints the same way next time.</summary>
    private void Change(Func<Sheet, PageSettings, PageSettings> change)
    {
        var sheets = _what == PrintWhat.Book && _forAll ? Printed : [Current];
        var changed = new List<(Sheet, PageSettings)>();
        foreach (var s in sheets)
        {
            var page = change(s, SettingsOf(s));
            if (!s.IsWorksheet)
            {
                _own[s] = page;
            }
            else if (page != SettingsOf(s))
            {
                changed.Add((s, page));
            }
        }
        if (changed.Count > 0)
        {
            // Which sheets it is for is chosen here, also while some are worked on together.
            _book.Do(() => _book.Editor.WithinTogether(() => _book.Editor.SetPages(changed)));
        }
        Recount();
    }

    private void Recount()
    {
        var before = _pages is { PageCount: > 0 } ? _pages.At(_shown) : ((SheetPages Part, int Number)?)null;
        _pages = new BookPages([.. Printed.Select(PagesOf)]);
        // The same sheet stays in view when another one has got more pages.
        _shown = before is { } b && _pages.StartOf(b.Part.Sheet) is >= 0 and var start ? start + Math.Min(b.Number, _pages.Parts.First(p => p.Sheet == b.Part.Sheet).PageCount - 1) : _shown;
        Show(_shown);
    }

    private SheetPages PagesOf(Sheet sheet)
    {
        var page = SettingsOf(sheet);
        if (_known.TryGetValue(sheet, out var known) && known.Page == page && known.What == _what)
        {
            return known.Pages;
        }
        var pages = new SheetPages(sheet, page, _book.PicturesOf(sheet), _book.Shell.FilePath ?? _book.SuggestedName, _now, _what == PrintWhat.Selection ? _book.Place.Areas : null, _what == PrintWhat.Selection || page.PrintArea is not null ? null : _extents.GetValueOrDefault(sheet));
        if (_what != PrintWhat.Selection && page.PrintArea is null)
        {
            _extents[sheet] = pages.Extent;
        }
        _known[sheet] = (page, _what, pages);
        return pages;
    }

    private void Show(int page)
    {
        _shown = Math.Clamp(page, 0, Math.Max(0, _pages.PageCount - 1));
        _scaleText = Math.Round(Scale * 100).ToString(_sheet.Book.Culture);
        RaiseAll();
        foreach (var f in Ends)
        {
            f.Changed();
        }
    }

    public double Scale => _pages.PageCount > 0 ? _pages.At(_shown).Part.Scale : 1;

    public int Shown
    {
        get => _shown;
        set => Show(value);
    }

    public System.Windows.Documents.DocumentPage? Preview => _pages.PageCount == 0 ? null : _pages.GetPage(_shown);

    public bool IsEmpty => _pages.PageCount == 0;

    public string EmptyText => Loc.Get(_what == PrintWhat.Book ? "Print_EmptyBook" : "Print_Empty");

    public string PageText => IsEmpty ? "" : Loc.F("Print_PageOf", _shown + 1, _pages.PageCount) + (_what == PrintWhat.Book ? " – " + Current.Name : "");

    public string ScaleShown => Loc.F("Print_ScaleNow", Math.Round(Scale * 100));

    /// <summary>The rarer charts and shapes come out as a box with a caption: the user should know before the paper is used up.</summary>
    public bool HasMissing => Printed.Any(s => _book.PicturesOf(s).Any(p => p is { Image: null, Chart: null, Slicer: null, Shape: null, IsButton: false } && p.Drawing.Prints));

    /// <summary>So are colours that are not shown because their rule takes too long.</summary>
    public bool HasSlowRules => Printed.Any(s => s.IsWorksheet && s.Rules.All.Any(s.Rules.IsSlow));

    /// <summary>As long as the page is seen: that may come out only while it is drawn.</summary>
    internal void Follow(bool on)
    {
        void Tell() => Raise(nameof(HasSlowRules));
        _following?.Invoke();
        _following = null;
        if (on)
        {
            _book.ContentChanged += Tell;
            _following = () => _book.ContentChanged -= Tell;
            Tell();
        }
    }

    private Action? _following;

    // ---- What ----

    public PrintWhat What
    {
        get => _what;
        set
        {
            if (value != _what)
            {
                _what = value;
                _shown = 0;
                _pages = new BookPages([.. Printed.Select(PagesOf)]);
                Show(value == PrintWhat.Book ? Math.Max(0, _pages.StartOf(_sheet)) : 0);
            }
        }
    }

    public string WholeText => SettingsOf(_sheet) is { PrintArea: not null } p ? Loc.F("Print_Area", string.Join(", ", p.AllAreas.Select(a => A1.Range(a)))) : Loc.F("Print_Whole", _sheet.Name);

    public string SelectionText => Loc.F("Print_Selection", string.Join(", ", _book.Place.Areas.Select(a => A1.Range(a))) is { Length: <= 60 } areas ? areas : A1.Range(_book.Place.Areas[0]) + "…");

    public string BookText => Loc.F("Print_Book", Sheets.Count);

    /// <summary>With one sheet the whole workbook is the same as the sheet.</summary>
    public bool HasSheets => Sheets.Count > 1;

    public bool IsBook => _what == PrintWhat.Book;

    public bool CanSelect => _sheet.IsWorksheet;

    public IReadOnlyList<SheetChoice> Sheets { get; }

    /// <summary>What is set holds for every sheet that is printed; otherwise only for the one that is seen.</summary>
    public bool ForAll
    {
        get => _forAll;
        set => Set(ref _forAll, value);
    }

    // ---- Paper ----

    public IReadOnlyList<Option<int>> Papers => [.. new[] { 9, 8, 11, 1, 5 }.Concat(new[] { Page.Paper }).Distinct().Select(p => new Option<int>(p, p switch { 9 => "A4", 8 => "A3", 11 => "A5", 70 => "A6", 66 => "A2", 1 => "Letter", 5 => "Legal", 13 => "B5 (JIS)", 12 => "B4 (JIS)", 27 => "DL", 28 => "C5", _ => Loc.F("Print_OtherPaper", p) }))];

    public Option<int>? Paper
    {
        get => Papers.First(p => p.Value == Page.Paper);
        set
        {
            if (value is not null && value.Value != Page.Paper)
            {
                Change((_, p) => p with { Paper = value.Value });
            }
        }
    }

    public bool Landscape
    {
        get => Page.Landscape;
        set => Change((_, p) => p with { Landscape = value });
    }

    public PrintFit Fit
    {
        get => Page switch
        {
            { FitWidth: true, Wide: 1, FitHeight: true, Tall: 1 } => PrintFit.Page,
            { FitWidth: true, Wide: 1, FitHeight: false } => PrintFit.Width,
            { FitWidth: true } or { FitHeight: true } => PrintFit.Pages,
            { Scale: 100 } => PrintFit.Normal,
            _ => PrintFit.Custom,
        };
        set
        {
            if (value == Fit)
            {
                return;
            }
            var now = (int)Math.Round(Scale * 100);
            Change((_, p) => value switch
            {
                PrintFit.Width => p with { FitWidth = true, Wide = 1, FitHeight = false, Tall = 1, Scale = 100 },
                PrintFit.Page => p with { FitWidth = true, Wide = 1, FitHeight = true, Tall = 1, Scale = 100 },
                PrintFit.Pages => p with { FitWidth = true, Wide = 1, FitHeight = true, Tall = 2, Scale = 100 },
                PrintFit.Custom => p with { FitWidth = false, FitHeight = false, Wide = 1, Tall = 1, Scale = now == 100 ? 90 : Math.Clamp(now, 10, 400) },
                _ => p with { FitWidth = false, FitHeight = false, Wide = 1, Tall = 1, Scale = 100 },
            });
        }
    }

    public bool IsCustom => Fit == PrintFit.Custom;

    public bool IsPages => Fit == PrintFit.Pages;

    /// <summary>On how many pages side by side; empty for as many as it takes.</summary>
    public string WideText
    {
        get => Page.FitWidth ? Page.Wide.ToString(_sheet.Book.Culture) : "";
        set => SetCount(value, (p, n) => p with { FitWidth = n is not null, Wide = n ?? 1 });
    }

    public string TallText
    {
        get => Page.FitHeight ? Page.Tall.ToString(_sheet.Book.Culture) : "";
        set => SetCount(value, (p, n) => p with { FitHeight = n is not null, Tall = n ?? 1 });
    }

    private void SetCount(string text, Func<PageSettings, int?, PageSettings> set)
    {
        var typed = text.Trim();
        if (typed.Length == 0 || int.TryParse(typed, out var n) && n is >= 1 and <= 999)
        {
            Change((_, p) => set(p, typed.Length == 0 ? null : int.Parse(typed, System.Globalization.CultureInfo.InvariantCulture)));
        }
        else
        {
            RaiseAll();
        }
    }

    public string ScaleText
    {
        get => _scaleText;
        set
        {
            if (int.TryParse(value.Trim().TrimEnd('%'), out var v) && v is >= 10 and <= 400)
            {
                Change((_, p) => p with { FitWidth = false, FitHeight = false, Wide = 1, Tall = 1, Scale = v });
            }
            else
            {
                _scaleText = value;
            }
        }
    }

    private static readonly (PrintMargins Kind, double Side, double End)[] Presets = [(PrintMargins.Normal, 0.7, 0.75), (PrintMargins.Narrow, 0.25, 0.75), (PrintMargins.Wide, 1, 1)];

    public IReadOnlyList<Option<PrintMargins>> MarginChoices => [.. Enum.GetValues<PrintMargins>().Where(m => m != PrintMargins.Own || MarginsNow == PrintMargins.Own).Select(m => new Option<PrintMargins>(m, Loc.Get("Margins_" + m)))];

    private PrintMargins MarginsNow => Presets.FirstOrDefault(p => p.Side == Page.Left && p.Side == Page.Right && p.End == Page.Top && p.End == Page.Bottom, (PrintMargins.Own, 0, 0)).Kind;

    public Option<PrintMargins>? Margins
    {
        get => MarginChoices.First(m => m.Value == MarginsNow);
        set
        {
            if (value is not null && value.Value is not PrintMargins.Own && value.Value != MarginsNow)
            {
                var x = Presets.First(x => x.Kind == value.Value);
                Change((_, p) => p with { Left = x.Side, Right = x.Side, Top = x.End, Bottom = x.End });
            }
        }
    }

    // ---- What else is on the page ----

    public bool GridLines
    {
        get => Page.GridLines;
        set => Change((_, p) => p with { GridLines = value });
    }

    public bool Headings
    {
        get => Page.Headings;
        set => Change((_, p) => p with { Headings = value });
    }

    public bool Center
    {
        get => Page.Center;
        set => Change((_, p) => p with { Center = value });
    }

    public bool Plain
    {
        get => Page.Plain;
        set => Change((_, p) => p with { Plain = value });
    }

    /// <summary>The rows at the top come on every page: the frozen ones, or the first.</summary>
    public bool RepeatTop
    {
        get => Page.TitleRows is not null;
        set => Change((s, p) => p with { TitleRows = value ? s.FrozenRows > 0 ? (s.FrozenFrom.Row, s.FrozenFrom.Row + s.FrozenRows - 1) : (p.PrintArea?.Row1 ?? 0, p.PrintArea?.Row1 ?? 0) : null });
    }

    public string RepeatText => Page.TitleRows is { } t ? Loc.F("Print_RepeatRows", t.First == t.Last ? $"{t.First + 1}" : $"{t.First + 1}–{t.Last + 1}") : Loc.Get("Print_Repeat");

    /// <summary>The same for the columns at the left, for a list wider than the paper.</summary>
    public bool RepeatLeft
    {
        get => Page.TitleCols is not null;
        set => Change((s, p) => p with { TitleCols = value ? s.FrozenCols > 0 ? (s.FrozenFrom.Col, s.FrozenFrom.Col + s.FrozenCols - 1) : (p.PrintArea?.Col1 ?? 0, p.PrintArea?.Col1 ?? 0) : null });
    }

    public string RepeatLeftText => Page.TitleCols is { } t ? Loc.F("Print_RepeatColsNow", t.First == t.Last ? A1.Col(t.First) : $"{A1.Col(t.First)}–{A1.Col(t.Last)}") : Loc.Get("Print_RepeatCols");

    // ---- Notes ----

    /// <summary>There are notes on what is printed.</summary>
    public bool HasNotes => Printed.Any(s => s.IsWorksheet && !s.Notes.IsEmpty);

    public IReadOnlyList<Option<NotesOnPaper>> NoteChoices =>
        [.. Enum.GetValues<NotesOnPaper>().Where(n => n != NotesOnPaper.AsShown || Page.Notes == n || Printed.Any(s => s.IsWorksheet && PaperParts.NotesOf(s).Count > 0)).Select(n => new Option<NotesOnPaper>(n, Loc.Get("PaperNotes_" + n)))];

    public Option<NotesOnPaper>? Notes
    {
        get => NoteChoices.First(n => n.Value == Page.Notes);
        set
        {
            if (value is not null && value.Value != Page.Notes)
            {
                Change((_, p) => p with { Notes = value.Value });
            }
        }
    }

    // ---- Page breaks ----

    private int Breaks => Printed.Where(s => s.IsWorksheet).Sum(s => PageBreaks.Of(s).Count);

    public bool HasBreaks => Breaks > 0;

    public string BreaksText => Loc.F(Printed.Any(s => s.IsWorksheet && !PageBreaks.Of(s).IsEmpty && SettingsOf(s).FitHeight) ? "Print_BreaksIdle" : "Print_Breaks", Breaks);

    private void ClearBreaks()
    {
        _book.Do(() => _book.Editor.WithinTogether(() => _book.Editor.ClearBreaks(Printed)));
        _known.Clear();
        Recount();
    }

    // ---- Header and footer ----

    private static string NameOf(HeaderField field) => Loc.Get("EndsField_" + field);

    private static bool Holds(string code, HeaderField field) => HeaderCode.Split(code).Any(p => HeaderCode.Read(p).Any(x => x.Field == field));

    private static string Without(string code, HeaderField field) => HeaderCode.Join([.. HeaderCode.Split(code).Select(p => HeaderCode.Read(p).Any(x => x.Field == field) ? "" : p)]);

    /// <summary>Puts something where there is room for it: in the middle, or at the right, or at the left; otherwise behind what is there.</summary>
    private static string With(string code, string what)
    {
        var parts = HeaderCode.Split(code);
        var at = parts[1].Length == 0 ? 1 : parts[2].Length == 0 ? 2 : parts[0].Length == 0 ? 0 : 1;
        parts[at] = parts[at].Length == 0 ? what : parts[at] + " " + what;
        return HeaderCode.Join(parts);
    }

    public bool PageNumbers
    {
        get => Holds(Page.Footer, HeaderField.Page) || Holds(Page.Header, HeaderField.Page);
        set
        {
            if (value != PageNumbers)
            {
                Change((_, p) => value ? Holds(p.Footer, HeaderField.Page) ? p : p with { Footer = Short(With(p.Footer, "&P / &N"), p.Footer) } : p with { Header = Without(p.Header, HeaderField.Page), Footer = Without(p.Footer, HeaderField.Page) });
            }
        }
    }

    public bool SheetTitle
    {
        get => Holds(Page.Header, HeaderField.Sheet);
        set
        {
            if (value != SheetTitle)
            {
                Change((_, p) => value ? Holds(p.Header, HeaderField.Sheet) ? p : p with { Header = Short(With(p.Header, "&\"-,Bold\"&A"), p.Header) } : p with { Header = Without(p.Header, HeaderField.Sheet) });
            }
        }
    }

    private static string Short(string code, string before) => code.Length <= HeaderCode.MaxLength ? code : before;

    /// <summary>The fields for words of the user's own are shown.</summary>
    public bool IsEndsOpen
    {
        get => _isEndsOpen;
        set => Set(ref _isEndsOpen, value);
    }

    public IReadOnlyList<EndField> Ends { get; }

    // Always the same ones: a field that was made anew would lose the keyboard while somebody is writing in it.
    public IReadOnlyList<EndField> HeaderEnds { get; }

    public IReadOnlyList<EndField> FooterEnds { get; }

    public string EndsHint => Loc.F("Ends_Hint", $"[{NameOf(HeaderField.Page)}]");

    /// <summary>What can be put in: the numbers of the pages, the date…</summary>
    public IReadOnlyList<Option<string>> EndsPieces { get; } = [.. new[] { HeaderField.Page, HeaderField.Pages, HeaderField.Date, HeaderField.Time, HeaderField.Sheet, HeaderField.File }.Select(f => new Option<string>($"[{NameOf(f)}]", NameOf(f)))];

    public string? EndsWrong => _endsWrong;

    public bool HasEndsWrong => _endsWrong is not null;

    internal string EndText(bool isFooter, int part) => HeaderCode.Say(HeaderCode.Read(HeaderCode.Split(isFooter ? Page.Footer : Page.Header)[part]), NameOf);

    internal void SetEnd(bool isFooter, int part, string text)
    {
        text = text.ReplaceLineEndings("\n");
        if (text == EndText(isFooter, part))
        {
            if (_endsWrong is not null)
            {
                _endsWrong = null;
                RaiseAll();
            }
            return;
        }
        string New(string code)
        {
            var parts = HeaderCode.Split(code);
            var look = HeaderCode.LookOf(HeaderCode.Read(parts[part]));
            if (parts[part].Length == 0 && EndsLook is { } others)
            {
                // Words in an empty place look like the others.
                look = new HeaderLook(Size: others.Size, Bold: EndsBold);
            }
            parts[part] = HeaderCode.Write(HeaderCode.Understand(text, NameOf, look));
            return HeaderCode.Join(parts);
        }
        if (New(isFooter ? Page.Footer : Page.Header).Length > HeaderCode.MaxLength)
        {
            _endsWrong = Loc.F("Ends_Long", HeaderCode.MaxLength);
            RaiseAll();
            return;
        }
        _endsWrong = null;
        Change((_, p) => isFooter ? p with { Footer = Short(New(p.Footer), p.Footer) } : p with { Header = Short(New(p.Header), p.Header) });
    }

    private IReadOnlyList<HeaderLook> EndsLooks => [.. new[] { Page.Header, Page.Footer }.SelectMany(HeaderCode.Split).Select(HeaderCode.Read).Where(p => p.Count > 0).Select(HeaderCode.LookOf)];

    private HeaderLook? EndsLook => EndsLooks.Count > 0 ? EndsLooks[0] : null;

    public IReadOnlyList<Option<int>> EndsSizes => [.. new[] { 0, 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28 }.Append((int)Math.Round(EndsLook?.Size ?? 0)).Distinct().Order().Select(n => new Option<int>(n, n == 0 ? Loc.Get("Ends_SizeUsual") : n.ToString(_sheet.Book.Culture)))];

    public Option<int>? EndsSize
    {
        get => EndsSizes.First(n => n.Value == (int)Math.Round(EndsLook?.Size ?? 0));
        set
        {
            if (value is not null && value.Value != (int)Math.Round(EndsLook?.Size ?? 0))
            {
                Dress(l => l with { Size = value.Value });
            }
        }
    }

    public bool EndsBold
    {
        get => EndsLooks is { Count: > 0 } looks && looks.All(l => l.Bold);
        set => Dress(l => l with { Bold = value });
    }

    private void Dress(Func<HeaderLook, HeaderLook> look) => Change((_, p) => p with { Header = Short(HeaderCode.Dress(p.Header, look), p.Header), Footer = Short(HeaderCode.Dress(p.Footer, look), p.Footer) });

    /// <summary>There is nothing above and below the first page, as on a cover.</summary>
    public bool FirstBare
    {
        get => Page is { OtherFirst: true, FirstHeader: "", FirstFooter: "" };
        set => Change((_, p) => p with { OtherFirst = value, FirstHeader = "", FirstFooter = "" });
    }

    /// <summary>The file says something else for the first page, or for every second one: that cannot be seen in the fields.</summary>
    public bool HasOtherEnds => Page is { OtherFirst: true } and not { FirstHeader: "", FirstFooter: "" } || Page.OtherEven;

    // ---- Printing ----

    private PaperKind PaperOf(int page)
    {
        var settings = _pages.At(page).Part.Settings;
        var (w, h) = (settings with { Landscape = false }).Size;
        PageMediaSizeName? name = settings.Paper switch
        {
            8 => PageMediaSizeName.ISOA3,
            9 or 10 => PageMediaSizeName.ISOA4,
            11 => PageMediaSizeName.ISOA5,
            66 => PageMediaSizeName.ISOA2,
            70 => PageMediaSizeName.ISOA6,
            1 or 2 => PageMediaSizeName.NorthAmericaLetter,
            5 => PageMediaSizeName.NorthAmericaLegal,
            7 => PageMediaSizeName.NorthAmericaExecutive,
            12 => PageMediaSizeName.JISB4,
            13 => PageMediaSizeName.JISB5,
            20 => PageMediaSizeName.NorthAmericaNumber10Envelope,
            27 => PageMediaSizeName.ISODLEnvelope,
            28 => PageMediaSizeName.ISOC5Envelope,
            _ => null,
        };
        return new PaperKind(name, w * 96, h * 96, settings.Landscape);
    }

    /// <summary>The name of the document, for the printer's list and for a PDF.</summary>
    private string DocumentName => (_book.Shell.FilePath is { } p ? Path.GetFileNameWithoutExtension(p) : _book.SuggestedName) + (_what != PrintWhat.Book && HasSheets ? " – " + _sheet.Name : "");

    private void Print()
    {
        try
        {
            if (_book.Shell.Host.Printing.Print(DocumentName, _pages, PaperOf))
            {
                _book.Shell.ShowToast(Loc.Get("Print_Sent"));
            }
        }
        catch (Exception e) when (e is PrintSystemException or PrintingCanceledException or System.Runtime.InteropServices.COMException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            _book.Shell.ShowToast(Loc.F("Print_Failed", e.Message));
        }
    }

    // ---- PDF ----

    public async Task SavePdfAsync()
    {
        var shell = _book.Shell;
        if (shell.IsProtected && await shell.AskAsync(Loc.Get("Pdf_OpenTitle"), Loc.Get("Pdf_OpenText"), [Loc.Get("Pdf_OpenGo")]) != 0)
        {
            return;
        }
        const string Ending = ".pdf";
        var name = string.Concat(DocumentName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = shell.Host.Picker.Save($"{Loc.Get("Pdf_Files")} (*{Ending})|*{Ending}", 1, shell.FilePath is { } own ? Path.GetDirectoryName(own)! : shell.Host.Paths.Documents, name + Ending);
        if (path is null)
        {
            return;
        }
        path = Path.GetFullPath(path);
        if (!path.EndsWith(Ending, StringComparison.OrdinalIgnoreCase))
        {
            path += Ending;
        }
        var pages = _pages;
        try
        {
            using (var file = new NewFile(path))
            {
                var pdf = new PdfDocument(file.Content, DocumentName, _sheet.Book.Culture.Name);
                var next = 0;
                var done = await shell.InPiecesAsync(() =>
                {
                    WritePage(pdf, pages, next++);
                    return next < pages.PageCount;
                }, () => Loc.F("Pdf_Busy", next, pages.PageCount));
                if (!done)
                {
                    shell.ShowToast(Loc.Get("Pdf_Stopped"));
                    return;
                }
                pdf.Finish();
                file.Keep();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 0x70 and 0x27: the disk is full; 0x20 and 0x21: another program holds the file.
            await shell.TellAsync(Loc.Get("Pdf_Failed"), Loc.F(e is UnauthorizedAccessException ? "Save_NoAccess" : (e.HResult & 0xFFFF) switch { 0x70 or 0x27 => "Save_DiskFull", 0x20 or 0x21 => "Pdf_InUse", _ => "Save_IoError" }, Path.GetFileName(path)));
            return;
        }
        switch (await shell.AskAsync(Loc.Get("Pdf_DoneTitle"), Loc.F("Pdf_DoneText", Path.GetFileName(path), pages.PageCount), [Loc.Get("Pdf_Open"), Loc.Get("Pdf_Folder")], Loc.Get("Common_Ok")))
        {
            case 0 when !shell.Host.Opener.OpenPdf(path):
                shell.ShowToast(Loc.Get("Pdf_NoProgram"));
                break;
            case 1:
                shell.Host.Opener.ShowInFolder(path);
                break;
        }
    }

    /// <summary>One page, with the links on it; every sheet has a line in the list at the side of the reader.</summary>
    public static void WritePage(PdfDocument pdf, BookPages pages, int number)
    {
        var (part, own) = pages.At(number);
        var page = part.GetPage(own);
        pdf.Add(page.Visual, page.Size, own == 0 ? part.Sheet.Name : null, part.LinksOn(own));
    }
}
