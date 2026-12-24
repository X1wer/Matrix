// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI.Printing;

/// <summary>How large the sheet comes out on paper.</summary>
public enum PrintFit { Normal, Width, Page, Custom }

public enum PrintMargins { Normal, Narrow, Wide, Own }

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
    private SheetPages _pages = null!;
    private int _shown;
    private bool _onlySelection;
    private string _scaleText = "";

    public PrintViewModel(WorkbookViewModel book)
    {
        _book = book;
        _sheet = book.Sheet;
        NextCommand = new RelayCommand(() => Shown++, () => Shown < _pages.PageCount - 1);
        PreviousCommand = new RelayCommand(() => Shown--, () => Shown > 0);
        PrintCommand = new RelayCommand(Print, () => _pages.PageCount > 0);
        Recount();
    }

    public ICommand NextCommand { get; }

    public ICommand PreviousCommand { get; }

    public ICommand PrintCommand { get; }

    public SheetPages Pages => _pages;

    private PageSettings Page => _own ?? PageSettings.Of(_sheet);

    /// <summary>For a sheet that consists of a chart: such sheets are kept as they are, so what is set here is good for this once.</summary>
    private PageSettings? _own;

    /// <summary>It has cells; much of what can be set is only about them.</summary>
    public bool IsWorksheet => _sheet.IsWorksheet;

    /// <summary>The settings are kept in the workbook, so the file prints the same way next time.</summary>
    private void Change(PageSettings page)
    {
        if (!IsWorksheet)
        {
            _own = page;
        }
        else if (page != Page)
        {
            _book.Do(() => _book.Editor.SetPage(_sheet, page));
        }
        Recount();
    }

    private void Recount()
    {
        _pages = new SheetPages(_sheet, Page, _book.PicturesOf(_sheet), _book.Shell.FilePath ?? _book.SuggestedName, DateTime.Now, _onlySelection ? _book.Place.Area : null);
        _shown = Math.Clamp(_shown, 0, Math.Max(0, _pages.PageCount - 1));
        _scaleText = Math.Round(_pages.Scale * 100).ToString(_sheet.Book.Culture);
        RaiseAll();
    }

    public int Shown
    {
        get => _shown;
        set
        {
            _shown = Math.Clamp(value, 0, Math.Max(0, _pages.PageCount - 1));
            RaiseAll();
        }
    }

    public System.Windows.Documents.DocumentPage? Preview => _pages.PageCount == 0 ? null : _pages.GetPage(_shown);

    public bool IsEmpty => _pages.PageCount == 0;

    public string PageText => IsEmpty ? "" : Loc.F("Print_PageOf", _shown + 1, _pages.PageCount);

    public string ScaleShown => Loc.F("Print_ScaleNow", Math.Round(_pages.Scale * 100));

    /// <summary>Shapes and the rarer charts come out as an empty box for now: the user should know before the paper is used up.</summary>
    public bool HasMissing => _book.PicturesOf(_sheet).Any(p => p.Image is null && p.Chart is null && p.Drawing.Prints);

    // ---- What ----

    public bool OnlySelection
    {
        get => _onlySelection;
        set
        {
            _onlySelection = value;
            Recount();
        }
    }

    public string WholeText => Page.PrintArea is { } a ? Loc.F("Print_Area", A1.Range(a)) : Loc.F("Print_Whole", _sheet.Name);

    public string SelectionText => Loc.F("Print_Selection", A1.Range(_book.Place.Area));

    // ---- Paper ----

    public IReadOnlyList<Option<int>> Papers => [.. new[] { 9, 8, 11, 1, 5 }.Concat(new[] { Page.Paper }).Distinct().Select(p => new Option<int>(p, p switch { 9 => "A4", 8 => "A3", 11 => "A5", 1 => "Letter", 5 => "Legal", _ => Loc.F("Print_OtherPaper", p) }))];

    public Option<int>? Paper
    {
        get => Papers.First(p => p.Value == Page.Paper);
        set
        {
            if (value is not null && value.Value != Page.Paper)
            {
                Change(Page with { Paper = value.Value });
            }
        }
    }

    public bool Landscape
    {
        get => Page.Landscape;
        set => Change(Page with { Landscape = value });
    }

    public PrintFit Fit
    {
        get => Page switch { { FitWidth: true, FitHeight: true } => PrintFit.Page, { FitWidth: true } => PrintFit.Width, { FitHeight: true } => PrintFit.Page, { Scale: 100 } => PrintFit.Normal, _ => PrintFit.Custom };
        set
        {
            if (value != Fit)
            {
                Change(Page with { FitWidth = value is PrintFit.Width or PrintFit.Page, FitHeight = value == PrintFit.Page, Scale = value == PrintFit.Custom ? Math.Clamp((int)Math.Round(_pages.Scale * 100) is 100 ? 90 : (int)Math.Round(_pages.Scale * 100), 10, 400) : 100 });
            }
        }
    }

    public bool IsCustom => Fit == PrintFit.Custom;

    public string ScaleText
    {
        get => _scaleText;
        set
        {
            if (int.TryParse(value.Trim().TrimEnd('%'), out var v) && v is >= 10 and <= 400)
            {
                Change(Page with { FitWidth = false, FitHeight = false, Scale = v });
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
                var p = Presets.First(x => x.Kind == value.Value);
                Change(Page with { Left = p.Side, Right = p.Side, Top = p.End, Bottom = p.End });
            }
        }
    }

    // ---- What else is on the page ----

    public bool GridLines
    {
        get => Page.GridLines;
        set => Change(Page with { GridLines = value });
    }

    public bool Headings
    {
        get => Page.Headings;
        set => Change(Page with { Headings = value });
    }

    public bool Center
    {
        get => Page.Center;
        set => Change(Page with { Center = value });
    }

    /// <summary>The rows at the top come on every page: the frozen ones, or the first.</summary>
    public bool RepeatTop
    {
        get => Page.TitleRows is not null;
        set
        {
            var first = Page.PrintArea?.Row1 ?? 0;
            Change(Page with { TitleRows = value ? _sheet.FrozenRows > 0 ? (0, _sheet.FrozenRows - 1) : (first, first) : null });
        }
    }

    public string RepeatText => Page.TitleRows is { } t ? Loc.F("Print_RepeatRows", t.First == t.Last ? $"{t.First + 1}" : $"{t.First + 1}–{t.Last + 1}") : Loc.Get("Print_Repeat");

    public bool PageNumbers
    {
        get => Page.Footer.Contains("&P", StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value != PageNumbers)
            {
                // A footer of the file's own that has more in it is only taken away when the user asks for it.
                Change(Page with { Footer = value ? Page.Footer + (Page.Footer.Contains("&C", StringComparison.Ordinal) ? "&R&P / &N" : "&C&P / &N") : "" });
            }
        }
    }

    public bool SheetTitle
    {
        get => Page.Header.Length > 0;
        set
        {
            if (value != SheetTitle)
            {
                Change(Page with { Header = value ? "&C&\"-,Bold\"&A" : "" });
            }
        }
    }

    // ---- Printing ----

    private void Print()
    {
        try
        {
            var dialog = new PrintDialog { UserPageRangeEnabled = true, MinPage = 1, MaxPage = (uint)_pages.PageCount, PageRange = new PageRange(1, _pages.PageCount) };
            Prepare(dialog.PrintTicket);
            if (dialog.ShowDialog() != true)
            {
                return;
            }
            // The user may have chosen another printer in the dialog: our paper goes with it.
            Prepare(dialog.PrintTicket);
            System.Windows.Documents.DocumentPaginator what = dialog.PageRangeSelection == PageRangeSelection.UserPages ? new Part(_pages, dialog.PageRange) : _pages;
            Mouse.OverrideCursor = Cursors.Wait;
            dialog.PrintDocument(what, _book.Shell.Title);
            _book.Shell.ShowToast(Loc.Get("Print_Sent"));
        }
        catch (Exception e) when (e is PrintSystemException or System.Runtime.InteropServices.COMException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _book.Shell.ShowToast(Loc.F("Print_Failed", e.Message));
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    private void Prepare(PrintTicket? ticket)
    {
        if (ticket is null)
        {
            return;
        }
        var page = Page;
        ticket.PageOrientation = page.Landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        var (w, h) = (page with { Landscape = false }).Size;
        ticket.PageMediaSize = page.Paper switch
        {
            8 => new PageMediaSize(PageMediaSizeName.ISOA3, w * 96, h * 96),
            9 => new PageMediaSize(PageMediaSizeName.ISOA4, w * 96, h * 96),
            11 => new PageMediaSize(PageMediaSizeName.ISOA5, w * 96, h * 96),
            1 or 2 => new PageMediaSize(PageMediaSizeName.NorthAmericaLetter, w * 96, h * 96),
            5 => new PageMediaSize(PageMediaSizeName.NorthAmericaLegal, w * 96, h * 96),
            _ => new PageMediaSize(w * 96, h * 96),
        };
    }

    /// <summary>Some of the pages.</summary>
    private sealed class Part(SheetPages all, PageRange range) : System.Windows.Documents.DocumentPaginator
    {
        private readonly int _first = Math.Clamp(Math.Min(range.PageFrom, range.PageTo), 1, all.PageCount) - 1;
        private readonly int _last = Math.Clamp(Math.Max(range.PageFrom, range.PageTo), 1, all.PageCount) - 1;

        public override bool IsPageCountValid => true;

        public override int PageCount => _last - _first + 1;

        public override Size PageSize { get => all.PageSize; set => all.PageSize = value; }

        public override System.Windows.Documents.IDocumentPaginatorSource? Source => null;

        public override System.Windows.Documents.DocumentPage GetPage(int pageNumber) => all.GetPage(_first + pageNumber);
    }
}
