// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A named style as it is shown in the list: written in its own look.</summary>
public sealed class StyleTile
{
    public StyleTile(NamedStyle style)
    {
        Style = style;
        var s = style.Look;
        // On its own background, which is white paper where it has none: the list shows what the style looks like; only what could not be read is made darker or lighter.
        var back = s.Fill is { } f ? CellPainter.ToColor(f) : Colors.White;
        var ink = s.Color is { } c ? CellPainter.ToColor(c) : Colors.Black;
        Back = Frozen(back);
        Ink = Frozen(CellPainter.Contrast(ink, back) >= 3 ? ink : CellPainter.Readable(ink, back));
        Family = FontNames.Family(s.FontName);
        Size = Math.Clamp(s.FontSize * TextMaker.Point, 16, 24);
        Weight = s.Bold ? FontWeights.Bold : FontWeights.Normal;
        Slant = s.Italic ? FontStyles.Italic : FontStyles.Normal;
        static double Width(Edge e) => !e.Visible ? 0 : e.Style switch { LineStyle.Thick or LineStyle.Double => 3, LineStyle.Medium => 2, _ => 1 };
        Lines = new Thickness(Width(s.Left), Width(s.Top), Width(s.Right), Width(s.Bottom));
        LineBrush = Frozen(new[] { s.Bottom, s.Top, s.Left, s.Right }.Where(e => e.Visible).Select(e => e.Color).FirstOrDefault() is { } line ? CellPainter.ToColor(line) : Colors.Black);
    }

    public NamedStyle Style { get; }

    public string Text => Style.Name;

    public Brush Back { get; }

    public Brush Ink { get; }

    public FontFamily Family { get; }

    public double Size { get; }

    public FontWeight Weight { get; }

    public FontStyle Slant { get; }

    public Thickness Lines { get; }

    public Brush LineBrush { get; }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public override string ToString() => Text;
}

/// <summary>Styles that belong together.</summary>
public sealed class StyleRow(StylesPanel panel, StyleGroup group, IReadOnlyList<StyleTile> tiles, StyleTile? chosen) : ObservableObject
{
    public string Title => Loc.Get("StyleGroup_" + group);

    public IReadOnlyList<StyleTile> Tiles => tiles;

    /// <summary>The style of the active cell; choosing another one gives it to the selected cells.</summary>
    public StyleTile? Chosen
    {
        get => chosen;
        set
        {
            if (value is not null && value != chosen)
            {
                panel.Pick(value);
            }
        }
    }
}

/// <summary>
/// Named styles: one press gives cells a whole look. Going along the list with the arrow keys tries one after the other; each of them starts from the cells as they were before,
/// and undoing takes back all of it at once.
/// </summary>
public sealed class StylesPanel : PanelViewModel
{
    public override bool WorksTogether => true;

    /// <summary>The last try: its step, and which cells it was for. Only the next try on the same cells takes its place.</summary>
    private (long Position, Sheet Sheet, IReadOnlyList<Sheet> Together, IReadOnlyList<Area> Areas)? _tried;
    private bool _busy;
    private IReadOnlyList<NamedStyle>? _known;
    private NamedStyle? _now;

    public StylesPanel(WorkbookViewModel book)
        : base(book, "Styles_Title")
    {
        KeepCommand = new RelayCommand(Keep, () => Book.IsWorksheet && NewName.Trim().Length > 0);
        ChangeCommand = new RelayCommand(Change, () => Own is not null);
        DeleteCommand = new RelayCommand(Delete, () => Own is not null);
        PlainCommand = new RelayCommand(() => Choose(new StyleTile(Editor.CellStyles.First(s => s.BuiltIn == 0))), () => Book.IsWorksheet);
        Read();
    }

    public override bool StartsAtTop => true;

    public IReadOnlyList<StyleRow> Rows { get; private set; } = [];

    public ICommand KeepCommand { get; }

    public ICommand ChangeCommand { get; }

    public ICommand DeleteCommand { get; }

    /// <summary>The ordinary style: takes colours, lines and fonts off.</summary>
    public ICommand PlainCommand { get; }

    public string NewName
    {
        get;
        set => Set(ref field, value);
    } = "";

    /// <summary>The style of one's own the active cell has.</summary>
    private NamedStyle? Own => _now is { IsOwn: true } own ? own : null;

    public bool HasOwn => Own is not null;

    public string OwnText => Own is { } own ? Loc.F("Styles_Own", own.Name) : "";

    public string NowText => Loc.F("Styles_Now", _now?.Name ?? Loc.Get("Styles_Plain"));

    private bool _isPicking;

    /// <summary>
    /// Chosen in one of the lists: the cells get it at once, but the list is still at its selection, and must not be made anew before that is over (WPF would go on with one that has nothing in it).
    /// </summary>
    internal void Pick(StyleTile tile)
    {
        _isPicking = true;
        try
        {
            Choose(tile);
        }
        finally
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() =>
            {
                _isPicking = false;
                Read();
            });
        }
    }

    internal void Choose(StyleTile tile)
    {
        var history = Book.Book.History;
        if (_busy || !Book.FinishTyping())
        {
            return;
        }
        IReadOnlyList<Area> areas = [.. Book.Place.Areas];
        if (_tried is { } last && last.Position == history.Position && last.Sheet == Book.Sheet && last.Together.SequenceEqual(Editor.Together) && last.Areas.SequenceEqual(areas) && history.UndoName is "undo.cellStyle" or "undo.together")
        {
            _busy = true;
            history.Undo();
            _busy = false;
        }
        _tried = null;
        if (Book.DoEach(sheet => Editor.ApplyStyle(sheet, areas, tile.Style.BuiltIn is { } id ? Editor.CellStyles.First(s => s.BuiltIn == id) : tile.Style)))
        {
            _tried = (history.Position, Book.Sheet, [.. Editor.Together], areas);
        }
        Read();
    }

    private void Keep()
    {
        var at = Book.Place.Active;
        if (Book.Do(() => Editor.KeepStyle(NewName, Book.Sheet, at.Row, at.Col)))
        {
            Book.Shell.ShowToast(Loc.F("Styles_Kept", NewName.Trim()));
            NewName = "";
        }
        Read();
    }

    /// <summary>The style takes over what the active cell looks like now, and with it all cells that have it.</summary>
    private void Change()
    {
        if (Own is { } own && Book.Place.Active is var at && Book.Do(() => Editor.KeepStyle(own.Name, Book.Sheet, at.Row, at.Col, replace: true)))
        {
            Book.Shell.ShowToast(Loc.F("Styles_Changed", own.Name));
        }
        Read();
    }

    private void Delete()
    {
        if (Own is { } own && Book.Do(() => Editor.DeleteStyle(own.Name, Book.Sheet)))
        {
            Book.Shell.ShowToast(Loc.F("Styles_Deleted", own.Name));
        }
        Read();
    }

    private void Read()
    {
        if (_busy || _isPicking)
        {
            return;
        }
        var (all, now) = (Editor.CellStyles, Book.IsWorksheet ? Editor.CellStyleAt(Book.Sheet, Book.Place.Active.Row, Book.Place.Active.Col) : null);
        if (!ReferenceEquals(all, _known) || now != _now)
        {
            (_known, _now) = (all, now);
            // The user's own ones first: they were made to be used.
            Rows = [.. all.Where(s => s.BuiltIn != 0).GroupBy(s => s.Group).OrderBy(g => g.Key == StyleGroup.Own ? -1 : (int)g.Key).Select(g =>
            {
                var tiles = g.Select(s => new StyleTile(s)).ToList();
                return new StyleRow(this, g.Key, tiles, tiles.Find(t => t.Style == now));
            })];
        }
        RaiseAll();
    }

    public override void PlaceChanged() => Read();

    public override void ContentChanged() => Read();

    public override void LanguageChanged()
    {
        _known = null;
        Read();
    }
}
