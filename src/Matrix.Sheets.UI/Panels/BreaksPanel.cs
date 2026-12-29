// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A place where one page ends and the next one begins.</summary>
/// <param name="Rows">Between two rows, not between columns.</param>
/// <param name="Line">The row or column the next page begins with.</param>
/// <param name="IsSet">Somebody has put it there; otherwise the paper is full.</param>
public sealed record BreakItem(bool Rows, int Line, bool IsSet)
{
    public override string ToString() => Loc.F((Rows, IsSet) switch { (true, true) => "Breaks_RowSet", (true, _) => "Breaks_RowOwn", (_, true) => "Breaks_ColSet", _ => "Breaks_ColOwn" }, Rows ? $"{Line + 1}" : A1.Col(Line));
}

/// <summary>The breaks between the pages in a list, with buttons for what the mouse does: each can be moved, put at the selected row, or taken away.</summary>
public sealed class BreaksPanel : PanelViewModel
{
    /// <summary>More of them nobody goes through one by one.</summary>
    private const int MostItems = 2_000;

    private bool _isReading;
    private BreakItem? _chosen;

    public BreaksPanel(WorkbookViewModel book)
        : base(book, "Breaks_Title")
    {
        UpCommand = new RelayCommand(() => Move(-1), () => Chosen is not null);
        DownCommand = new RelayCommand(() => Move(1), () => Chosen is not null);
        HereCommand = new RelayCommand(() => MoveTo(Chosen!.Rows ? Book.Place.Area.Row1 : Book.Place.Area.Col1), () => Chosen is not null);
        DropCommand = new RelayCommand(() =>
        {
            var (at, gone) = (Items.ToList().IndexOf(Chosen!), Chosen!);
            if (Book.DropBreak(gone.Rows, gone.Line))
            {
                Read();
                Pick(Items.ElementAtOrDefault(Math.Min(at, Items.Count - 1)), show: true);
            }
        }, () => Chosen is { IsSet: true });
        AddCommand = new RelayCommand(row =>
        {
            Book.BreakCommand.Execute(row);
            Read();
            var line = (string)row! == "row" ? Book.Place.Area.Row1 : Book.Place.Area.Col1;
            Chosen = Items.FirstOrDefault(i => i.Rows == ((string)row! == "row") && i.Line == line) ?? Chosen;
        });
        ClearCommand = new RelayCommand(() => Book.BreakCommand.Execute("clear"), () => Items.Any(i => i.IsSet));
        Read();
    }

    public override bool IsEntered => true;

    public override bool StartsAtTop => true;

    public ICommand UpCommand { get; }

    public ICommand DownCommand { get; }

    /// <summary>The page is to begin with the row (or column) that is selected on the sheet.</summary>
    public ICommand HereCommand { get; }

    public ICommand DropCommand { get; }

    /// <summary>A new one at the selected row, or column.</summary>
    public ICommand AddCommand { get; }

    public ICommand ClearCommand { get; }

    public IReadOnlyList<BreakItem> Items { get; private set; } = [];

    public BreakItem? Chosen
    {
        get => _chosen;
        set
        {
            if (!_isReading && !Equals(_chosen, value))
            {
                Pick(value, show: true);
            }
        }
    }

    /// <param name="item">What is chosen now.</param>
    /// <param name="show">The sheet scrolls there. Not when the list has only been read anew: somebody may be working elsewhere on the sheet.</param>
    private void Pick(BreakItem? item, bool show)
    {
        if (!Equals(_chosen, item))
        {
            _chosen = item;
            Raise(nameof(Chosen));
            Raise(nameof(HasChosen));
            Raise(nameof(UpText));
            Raise(nameof(DownText));
            Raise(nameof(HereText));
            CommandManager.InvalidateRequerySuggested();
        }
        if (show && item is not null)
        {
            Book.ShowBreak(item.Rows, item.Line);
        }
    }

    public bool HasChosen => Chosen is not null;

    public bool IsEmpty => Items.Count == 0;

    public string UpText => Loc.Get(Chosen is { Rows: false } ? "Breaks_Left" : "Breaks_Up");

    public string DownText => Loc.Get(Chosen is { Rows: false } ? "Breaks_Right" : "Breaks_Down");

    public string HereText => Chosen is { Rows: false } ? Loc.F("Breaks_HereCol", A1.Col(Book.Place.Area.Col1)) : Loc.F("Breaks_HereRow", Book.Place.Area.Row1 + 1);

    /// <summary>How many pages there are.</summary>
    public string Summary { get; private set; } = "";

    private void Read()
    {
        var edges = Book.IsWorksheet ? Book.PagesNow(Book.Sheet) : null;
        var chosen = Chosen;
        _isReading = true;
        Items = edges is null ? [] : [.. edges.MovableRows.Order().Select(r => new BreakItem(true, r, edges.SetRows.Contains(r))).Take(MostItems), .. edges.MovableCols.Order().Select(c => new BreakItem(false, c, edges.SetCols.Contains(c))).Take(MostItems)];
        Summary = edges is null ? Loc.Get("Breaks_NoPages") : Loc.F("Breaks_Pages", edges.Pages!.Count, edges.Set.Count);
        Raise(nameof(Items));
        Raise(nameof(IsEmpty));
        Raise(nameof(Summary));
        _isReading = false;
        // The nearest one, when that has gone; at first the one nearest to where the user is.
        Pick(chosen is null ? Items.Where(i => i.Rows).MinBy(i => Math.Abs(i.Line - Book.Place.Active.Row)) ?? Items.FirstOrDefault() : Items.FirstOrDefault(i => i.Rows == chosen.Rows && i.Line == chosen.Line) ?? Items.Where(i => i.Rows == chosen.Rows).MinBy(i => Math.Abs(i.Line - chosen.Line)) ?? Items.FirstOrDefault(), show: false);
        Raise(nameof(Chosen));
    }

    private void Move(int by) => MoveTo(Book.NextLine(Chosen!.Rows, Chosen.Line, by));

    private void MoveTo(int line)
    {
        var (rows, from) = (Chosen!.Rows, Chosen.Line);
        if (line != from && Book.MoveBreak(rows, from, line) is { } now)
        {
            Read();
            Pick(Items.FirstOrDefault(i => i.Rows == rows && i.Line == now) ?? Chosen, show: true);
        }
    }

    public override void PlaceChanged() => Raise(nameof(HereText));

    public override void ContentChanged() => Read();

    public override void SheetChanged()
    {
        _chosen = null;
        Read();
    }

    public override void LanguageChanged()
    {
        Read();
        RaiseAll();
    }
}
