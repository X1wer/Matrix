// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Sheets.UI.Panels;

/// <summary>What a column is sorted by: the usual order, words in an order of their own, or a colour.</summary>
/// <param name="Text">What it is called.</param>
/// <param name="Order">The words in their order.</param>
/// <param name="Color">The colour that comes first.</param>
/// <param name="IsOwn">The user writes the order down.</param>
public sealed record SortWay(string Text, IReadOnlyList<string>? Order = null, ColorChoice? Color = null, bool IsOwn = false)
{
    public override string ToString() => Text;

    public bool IsSame(SortWay other) => IsOwn == other.IsOwn && Color == other.Color && (Order ?? []).SequenceEqual(other.Order ?? []);
}

/// <summary>One line of the sorting panel.</summary>
public sealed class SortLine : ObservableObject
{
    private Option<int>? _column;
    private SortWay? _way;
    private bool _descending;
    private string _words = "";

    public required int Number { get; init; }

    /// <summary>What there is to sort a column by.</summary>
    public required Func<int, IReadOnlyList<SortWay>> WaysOf { get; init; }

    /// <summary>The different texts of a column, to begin an order of one's own with.</summary>
    public required Func<int, IReadOnlyList<string>> WordsOf { get; init; }

    public string Label => Loc.Get(Number == 0 ? "Sort_By" : "Sort_Then");

    public string WayLabel => Loc.F("Sort_How", Number + 1);

    public string WordsLabel => Loc.F("Sort_Words", Number + 1);

    public Option<int>? Column
    {
        get => _column;
        set
        {
            var was = _column?.Value;
            if (Set(ref _column, value) && value?.Value != was)
            {
                Ways = value is { Value: >= 0 } c ? WaysOf(c.Value) : [];
                _way = null;
                Raise(nameof(Ways));
                Raise(nameof(Way));
                RaiseWay();
            }
        }
    }

    public bool HasColumn => _column is { Value: >= 0 };

    public IReadOnlyList<SortWay> Ways { get; private set; } = [];

    /// <summary>Reads the column again: colours or words may have come into it.</summary>
    public void Refresh()
    {
        var was = _way;
        Ways = HasColumn ? WaysOf(_column!.Value) : [];
        Raise(nameof(Ways));
        _way = was is null ? null : Ways.FirstOrDefault(w => w.IsSame(was));
        Raise(nameof(Way));
        RaiseWay();
    }

    public SortWay? Way
    {
        get => _way ?? (Ways.Count > 0 ? Ways[0] : null);
        set
        {
            if (value is null)
            {
                return;
            }
            if (Set(ref _way, value))
            {
                if (value.IsOwn && Words.Trim().Length == 0 && HasColumn)
                {
                    // The words there are: they only have to be put in order.
                    Words = string.Join(Environment.NewLine, WordsOf(_column!.Value));
                }
                RaiseWay();
            }
        }
    }

    public bool IsOwn => Way?.IsOwn == true;

    private void RaiseWay()
    {
        foreach (var name in new[] { nameof(HasColumn), nameof(IsOwn), nameof(UpText), nameof(DownText) })
        {
            Raise(name);
        }
    }

    /// <summary>An order of the user's own, a word in a line.</summary>
    public string Words
    {
        get => _words;
        set => Set(ref _words, value);
    }

    public IReadOnlyList<string> OwnOrder => [.. Words.Split(['\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.CurrentCultureIgnoreCase)];

    public bool Descending
    {
        get => _descending;
        set => Set(ref _descending, value);
    }

    public string UpText => Loc.Get(Way?.Color is null ? "Sort_Up" : "Sort_OnTop");

    public string DownText => Loc.Get(Way?.Color is null ? "Sort_Down" : "Sort_AtBottom");
}

/// <summary>Sorting by several columns, by colours and in orders of one's own; or columns by what stands in some rows.</summary>
public sealed class SortPanel : PanelViewModel
{
    private const int MostLines = 8;
    private const int MostListed = 300;

    /// <summary>In a very long list the beginning tells what there is.</summary>
    private const int MostLookedAt = 100_000;

    private readonly Sheet _sheet;
    private bool _header;
    private bool _across;
    private string _names = "";
    private bool _isList;

    public SortPanel(WorkbookViewModel book)
        : base(book, "Sort_Title2")
    {
        _sheet = book.Sheet;
        FindArea();
        _header = book.Editor.LooksLikeHeader(book.Sheet, Area);
        Lines = [.. Enumerable.Range(0, 3).Select(MakeLine)];
        Lines[0].Column = Columns.FirstOrDefault(c => c.Value == book.Place.Active.Col - Area.Col1) ?? Columns[0];
        SortCommand = new RelayCommand(Sort, () => Lines.Any(l => l.HasColumn) && (Across ? Area.Cols : Area.Rows) > 1);
        MoreCommand = new RelayCommand(() => Lines.Add(MakeLine(Lines.Count)), () => Lines.Count < MostLines);
    }

    private SortLine MakeLine(int number) => new() { Number = number, WaysOf = WaysOf, WordsOf = WordsOf };

    public Area Area { get; private set; }

    public string AreaText => Loc.F("Sort_Area", A1.Range(Area));

    /// <summary>Several selected cells, or else the list around the active one.</summary>
    private void FindArea()
    {
        Area = Book.Place.Area is { Count: > 1 } a && !Book.IsMerged ? a.IsWholeCols || a.IsWholeRows ? a.Intersect(_sheet.UsedArea) ?? a with { Row2 = a.Row1, Col2 = a.Col1 } : a : Editor.ListRegion(_sheet, Book.Place.Area);
        _names = NamesAbove();
        _isList = Editor.ListRegion(_sheet, Area.Of(Area.Row1, Area.Col1)) == Area;
    }

    private string NamesAbove() => string.Join('\t', Enumerable.Range(Area.Col1, Math.Min(Area.Cols, MostListed)).Select(c => Editor.Shown(_sheet, Area.Row1, c)));

    public override void SheetChanged() => Book.ClosePanel();

    /// <summary>Rows or columns put in or taken out have moved the list, or made it longer.</summary>
    public override void ContentChanged()
    {
        if (!Book.Book.Sheets.Contains(_sheet) || Book.Sheet != _sheet)
        {
            return;
        }
        if (NamesAbove() == _names && (!_isList || Editor.ListRegion(_sheet, Area.Of(Area.Row1, Area.Col1)) == Area))
        {
            foreach (var l in Lines.Where(l => l.HasColumn))
            {
                l.Refresh();
            }
            return;
        }
        var chosen = Lines.Select(l => l.Column?.Value).ToList();
        FindArea();
        ShowColumns(chosen);
        Raise(nameof(AreaText));
    }

    private void ShowColumns(List<int?> chosen)
    {
        Raise(nameof(Columns));
        for (var i = 0; i < Lines.Count; i++)
        {
            Lines[i].Column = Columns.FirstOrDefault(c => c.Value == chosen[i]);
        }
    }

    public ObservableCollection<SortLine> Lines { get; }

    public ICommand SortCommand { get; }

    /// <summary>One more column to sort by.</summary>
    public ICommand MoreCommand { get; }

    public override ICommand? DefaultCommand => SortCommand;

    public bool Header
    {
        get => _header;
        set
        {
            var chosen = Lines.Select(l => l.Column?.Value).ToList();
            if (Set(ref _header, value))
            {
                ShowColumns(chosen);
            }
        }
    }

    public string HeaderText => Loc.Get(Across ? "Sort_HeaderAcross" : "Sort_Header");

    /// <summary>The columns are put in order, by what stands in some rows.</summary>
    public bool Across
    {
        get => _across;
        set
        {
            if (Set(ref _across, value))
            {
                Raise(nameof(HeaderText));
                Raise(nameof(Columns));
                foreach (var l in Lines)
                {
                    l.Column = null;
                }
                Lines[0].Column = Columns.FirstOrDefault(c => c.Value == (value ? Book.Place.Active.Row - Area.Row1 : Book.Place.Active.Col - Area.Col1)) ?? Columns[0];
            }
        }
    }

    public IReadOnlyList<Option<int>> Columns =>
    [
        new(-1, "–"),
        .. Enumerable.Range(0, Math.Min(Across ? Area.Rows : Area.Cols, MostListed)).Select(i =>
        {
            var name = Header ? (Across ? Editor.Shown(_sheet, Area.Row1 + i, Area.Col1) : Editor.Shown(_sheet, Area.Row1, Area.Col1 + i)).ReplaceLineEndings(" ").Trim() : "";
            var (place, plain) = Across ? ((Area.Row1 + i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "Row_Name") : (A1.Col(Area.Col1 + i), "Column_Name");
            return new Option<int>(i, name.Length > 0 ? $"{name} ({place})" : Loc.F(plain, place));
        }),
    ];

    // ---- What there is to sort by ----

    private IReadOnlyList<SortWay> WaysOf(int column)
    {
        var usual = new SortWay(Loc.Get("Sort_Usual"));
        if (Across)
        {
            return [usual, .. Known(Words(column)), new SortWay(Loc.Get("Sort_Own"), IsOwn: true)];
        }
        var content = Editor.FilterContentOf(_sheet, Looked, new XElement("none"), column);
        var words = content.Values.Select(v => v.Text).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var choices = _sheet.Checks.ChoicesAt(Math.Min(Area.Row2, Area.Row1 + 1), Area.Col1 + column)?.Shown.Select(c => c.Text).Where(t => t.Length > 0).Take(SortStep.MostWords).ToList();
        return
        [
            usual,
            .. choices is { Count: > 1 } ? (SortWay[])[new SortWay(Loc.F("Sort_ByChoices", Few(choices)), choices)] : [],
            .. Known(words),
            .. content.Colors.Select(c => new SortWay(new ColorItem(c).Text, null, c)),
            new SortWay(Loc.Get("Sort_Own"), IsOwn: true),
        ];
    }

    private Area Looked => (Header ? Area : Area with { Row1 = Area.Row1 - 1 }) is var a && a.Rows > MostLookedAt ? a with { Row2 = a.Row1 + MostLookedAt } : a;

    /// <summary>The orders of the calendar and those the user has made, as far as a column has words of them.</summary>
    private IEnumerable<SortWay> Known(IReadOnlySet<string> words) => Book.SheetsModule.Settings.FillLists.Concat(Book.SheetsModule.Settings.SortOrders).Distinct().Select(o => (IReadOnlyList<string>)o.Split('\n')).Concat(Calendar())
        .Where(o => o.Count(words.Contains) >= Math.Min(2, words.Count) && words.Count > 0).Select(o => new SortWay(Few(o), o)).DistinctBy(w => w.Text);

    /// <summary>Days begin with Monday, as people count them here; months with January.</summary>
    private IEnumerable<IReadOnlyList<string>> Calendar()
    {
        foreach (var culture in new[] { _sheet.Book.Culture, System.Globalization.CultureInfo.GetCultureInfo("en-US") }.Distinct())
        {
            var f = culture.DateTimeFormat;
            yield return [.. f.DayNames[1..], f.DayNames[0]];
            yield return [.. f.AbbreviatedDayNames[1..], f.AbbreviatedDayNames[0]];
            yield return f.MonthNames[..12];
            yield return f.AbbreviatedMonthNames[..12];
            if (f.AbbreviatedMonthNames.Any(m => m.EndsWith('.')))
            {
                yield return [.. f.AbbreviatedMonthNames[..12].Select(m => m.TrimEnd('.'))];
            }
        }
    }

    private static string Few(IReadOnlyList<string> words) => string.Join(", ", words.Take(3)) + (words.Count > 3 ? "…" : "");

    private HashSet<string> Words(int row) => [.. Enumerable.Range(Area.Col1, Math.Min(Area.Cols, MostListed)).Select(c => Editor.Shown(_sheet, Area.Row1 + row, c).Trim()).Where(t => t.Length > 0)];

    private IReadOnlyList<string> WordsOf(int column) => Across ? [.. Words(column).Order(StringComparer.CurrentCulture)]
        : [.. Editor.FilterContentOf(_sheet, Looked, new XElement("none"), column).Values.Select(v => v.Text.ReplaceLineEndings(" ")).Take(200)];

    private void Sort()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        // The list may have become longer by what has just been typed.
        ContentChanged();
        var keys = new List<SortKey>();
        foreach (var l in Lines.Where(l => l.HasColumn))
        {
            var order = l.Way?.IsOwn == true ? l.OwnOrder : l.Way?.Order;
            if (l.Way?.IsOwn == true && (order!.Count == 0 || order.Count > SortStep.MostWords))
            {
                Book.Shell.ShowToast(Loc.F("Sort_NoWords", SortStep.MostWords));
                return;
            }
            var key = new SortKey(l.Column!.Value, l.Descending) { Order = order, On = l.Way?.Color is { } c ? c.OfText ? SortOn.Text : SortOn.Fill : SortOn.Values, Color = l.Way?.Color?.Color };
            // The same column can come again, as long as another colour is meant.
            if (!keys.Exists(k => k.Column == key.Column && k.On == key.On && k.Color == key.Color))
            {
                keys.Add(key);
            }
            if (l.Way?.IsOwn == true)
            {
                Remember(order!);
            }
        }
        if (Book.Do(() => Editor.Sort(_sheet, Area, keys, Header, Across)))
        {
            Book.Place.Select(Area);
            _names = NamesAbove();
            Book.Shell.ShowToast(Loc.Get("Sort_DoneShort"));
        }
    }

    /// <summary>An order of the user's own is offered the next time as well, in every workbook.</summary>
    private void Remember(IReadOnlyList<string> order)
    {
        const int Most = 20;
        var text = string.Join('\n', order);
        if (Book.SheetsModule.Settings.SortOrders.LastOrDefault() != text && text.Length <= 5000)
        {
            Book.SheetsModule.ChangeSettings(s =>
            {
                s.SortOrders.Remove(text);
                s.SortOrders.Add(text);
                s.SortOrders.RemoveRange(0, Math.Max(0, s.SortOrders.Count - Most));
            });
        }
    }
}
