// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A value in the list of a filtered column, or some days that belong together: a year, a month, a day.</summary>
public sealed class FilterItem : ObservableObject
{
    private bool? _isOn;
    private bool _isOpen;

    public FilterItem(string text, bool? isOn, bool isBlank = false)
    {
        (Text, Name, _isOn, IsBlank) = (text, text, isOn, isBlank);
        FoldCommand = new RelayCommand(() => IsOpen = !IsOpen);
    }

    /// <summary>What stands beside the box: "15." within a month.</summary>
    public string Text { get; init; }

    /// <summary>The whole name: "15 January 2024".</summary>
    public string Name { get; init; }

    public bool IsBlank { get; }

    /// <summary>Which days it stands for; none for a value.</summary>
    public DayPart? Part { get; init; }

    public FilterItem? Parent { get; init; }

    public List<FilterItem> Children { get; } = [];

    public bool IsParent => Children.Count > 0;

    public bool IsDay => Part is not null && Children.Count == 0;

    /// <summary>The button that opens it. Days have none, but its place is left free, so that they stand under their month.</summary>
    public Visibility FoldPlace => IsParent ? Visibility.Visible : IsDay ? Visibility.Hidden : Visibility.Collapsed;

    public Thickness Indent => new((Parent is null ? 0 : Parent.Parent is null ? 1 : 2) * 22, 0, 0, 0);

    /// <summary>Told when it is opened or closed.</summary>
    public Action? Folded { get; init; }

    public ICommand FoldCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (Set(ref _isOpen, value))
            {
                Raise(nameof(FoldText));
                Folded?.Invoke();
            }
        }
    }

    public string FoldText => Loc.F(_isOpen ? "Filter_FoldDays" : "Filter_UnfoldDays", Name);

    /// <summary>What a screen reader says of it.</summary>
    public override string ToString() => Name;

    /// <summary>Null when only a part of its days is shown. Pressing it then shows all of them.</summary>
    public bool? IsOn
    {
        get => _isOn;
        set
        {
            SetQuietly(_isOn is null ? true : value);
            Parent?.Sum();
        }
    }

    /// <summary>It and everything in it.</summary>
    public void SetQuietly(bool? on)
    {
        Set(ref _isOn, on, nameof(IsOn));
        foreach (var c in Children)
        {
            c.SetQuietly(on);
        }
    }

    /// <summary>What is ticked in it decides how it looks itself.</summary>
    public void Sum()
    {
        Set(ref _isOn, Children.TrueForAll(c => c._isOn == true) ? true : Children.TrueForAll(c => c._isOn == false) ? false : null, nameof(IsOn));
        Parent?.Sum();
    }

    /// <summary>The days in it, or itself.</summary>
    public IEnumerable<FilterItem> Leaves => Children.Count == 0 ? [this] : Children.SelectMany(c => c.Leaves);
}

/// <summary>A colour to filter or sort by, with its name.</summary>
public sealed record ColorItem(ColorChoice Choice)
{
    public SampleLook Sample { get; } = new(new StyleChange { Fill = Choice.OfText ? null : Choice.Color?.Value, Color = Choice.OfText ? Choice.Color?.Value : null });

    public string Text => Choice.Color is not { } c ? Loc.Get(Choice.OfText ? "Filter_UsualInk" : "Filter_NoFill") : Loc.F(Choice.OfText ? "Step_Ink" : "Step_Fills", Swatches.Nearest(c));

    public override string ToString() => Text;
}

/// <summary>What a filtered column shows.</summary>
public sealed class FilterPanel : PanelViewModel
{
    private const int MostShown = 2000;

    private readonly Sheet _sheet;
    private readonly int _row;
    private readonly int _col;
    private readonly string _header;
    private List<FilterItem> _values = [];
    private List<FilterItem> _years = [];
    private FilterContent _read = new() { Values = [] };
    private FilterChoice? _choice;
    private string _search = "";
    private Option<string>? _operator1;
    private Option<string>? _operator2;
    private string _value1 = "";
    private string _value2 = "";
    private bool _either;
    private string _count = "10";
    private Option<bool>? _smallest;
    private Option<bool>? _percent;
    private Option<string>? _period;

    public FilterPanel(WorkbookViewModel book, int row, int col)
        : base(book, "Filter_Title")
    {
        _sheet = book.Sheet;
        _row = row;
        _col = col;
        _header = Editor.Shown(_sheet, row, col);
        ApplyCommand = new RelayCommand(Apply, () => Leaves.Any(i => i.IsOn != false));
        ApplyRulesCommand = new RelayCommand(ApplyRules, () => Operator1?.Value.Length > 0 && Value1.Length > 0);
        ClearCommand = new RelayCommand(() => Set(null));
        AllCommand = new RelayCommand(on => SetAll((bool)on!));
        SortUpCommand = new RelayCommand(() => Sort(false));
        SortDownCommand = new RelayCommand(() => Sort(true));
        ColorCommand = new RelayCommand(c => Set(new FilterChoice { Color = ((ColorItem)c!).Choice }));
        ApplyTopCommand = new RelayCommand(ApplyTop);
        AverageCommand = new RelayCommand(a => Set(new FilterChoice { Period = (string)a! }));
        ApplyPeriodCommand = new RelayCommand(() => Set(new FilterChoice { Period = Period!.Value }), () => Period?.Value.Length > 0);
        Read();
    }

    public ICommand ApplyCommand { get; }

    public ICommand ApplyRulesCommand { get; }

    public ICommand ClearCommand { get; }

    public ICommand AllCommand { get; }

    public ICommand SortUpCommand { get; }

    public ICommand SortDownCommand { get; }

    /// <summary>Shows what has a colour.</summary>
    public ICommand ColorCommand { get; }

    public ICommand ApplyTopCommand { get; }

    /// <summary>Shows what is above or below the average.</summary>
    public ICommand AverageCommand { get; }

    public ICommand ApplyPeriodCommand { get; }

    public override ICommand? DefaultCommand => ApplyCommand;

    public string ColumnName => Editor.Shown(_sheet, _row, _col) is { Length: > 0 } t ? $"{t} ({A1.Col(_col)})" : Loc.F("Column_Name", A1.Col(_col));

    /// <summary>What the column has been told to show, unless the ticks below say it.</summary>
    public string? NowText { get; private set; }

    /// <summary>The values that can be seen in the list: the years open into months, those into days.</summary>
    public IReadOnlyList<FilterItem> Items { get; private set; } = [];

    /// <summary>Said when not every value fits in the list.</summary>
    public string? MoreText { get; private set; }

    public IReadOnlyList<ColorItem> Colors { get; private set; } = [];

    public bool HasNumbers => _read.HasNumbers;

    public bool HasDays => _read.Days.Count > 0;

    private IEnumerable<FilterItem> Leaves => _years.SelectMany(y => y.Leaves).Concat(_values);

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
            {
                // What is searched for is what the user wants to see.
                foreach (var i in Leaves)
                {
                    i.SetQuietly(value.Length == 0 || Fits(i));
                }
                SumDays();
                ShowItems();
            }
        }
    }

    public IReadOnlyList<Option<string>> Operators =>
    [
        new("", "–"),
        .. new[] { "equal", "notEqual", "greaterThan", "greaterThanOrEqual", "lessThan", "lessThanOrEqual", "begins", "ends", "contains", "lacks" }.Select(o => new Option<string>(o, Loc.Get("Rule_" + o))),
    ];

    public Option<string>? Operator1
    {
        get => _operator1;
        set => Set(ref _operator1, value);
    }

    public Option<string>? Operator2
    {
        get => _operator2;
        set => Set(ref _operator2, value);
    }

    public string Value1
    {
        get => _value1;
        set => Set(ref _value1, value);
    }

    public string Value2
    {
        get => _value2;
        set => Set(ref _value2, value);
    }

    /// <summary>One of the two conditions is enough.</summary>
    public bool Either
    {
        get => _either;
        set => Set(ref _either, value);
    }

    // ---- The largest and the smallest ----

    public IReadOnlyList<Option<bool>> Ends => [new(false, Loc.Get("Filter_Largest")), new(true, Loc.Get("Filter_Smallest"))];

    public Option<bool>? Smallest
    {
        get => _smallest ??= Ends[0];
        set => Set(ref _smallest, value);
    }

    public string Count
    {
        get => _count;
        set => Set(ref _count, value);
    }

    public IReadOnlyList<Option<bool>> Units => [new(false, Loc.Get("Filter_Pieces")), new(true, Loc.Get("Filter_Percent"))];

    public Option<bool>? Percent
    {
        get => _percent ??= Units[0];
        set => Set(ref _percent, value);
    }

    // ---- The calendar ----

    public IReadOnlyList<Option<string>> Periods => [new("", "–"), .. PeriodText.Offered.Select(p => new Option<string>(p, PeriodText.Of(p)))];

    public Option<string>? Period
    {
        get => _period;
        set => Set(ref _period, value);
    }

    public override void LanguageChanged()
    {
        (_smallest, _percent, _period, _operator1, _operator2) = (null, null, null, null, null);
        Read();
        base.LanguageChanged();
    }

    // ---- Reading ----

    private void Read()
    {
        Take(ReadContent());
        ShowItems();
        ShowChoice();
        Raise(nameof(ColumnName));
    }

    private FilterContent ReadContent()
    {
        if (Editor.FilterAt(_sheet, _row, _col) is not { } f)
        {
            (_choice, NowText) = (null, null);
            return new FilterContent { Values = [] };
        }
        (_choice, var known) = Editor.FilterChoiceOf(f.Filter, f.Column);
        NowText = !known ? Loc.Get("Filter_Unknown") : _choice is null or { Values: not null } ? null : Loc.F("Filter_Now", StepText.Of(_choice));
        return Editor.FilterContentOf(_sheet, f.Area, f.Filter, f.Column);
    }

    /// <summary>The fields have what the column is filtered by.</summary>
    private void ShowChoice()
    {
        if (_choice?.Top is { } top)
        {
            (_count, _smallest, _percent) = (top.Count.ToString(CultureInfo.InvariantCulture), Ends[top.Smallest ? 1 : 0], Units[top.Percent ? 1 : 0]);
            Raise(nameof(Count));
            Raise(nameof(Smallest));
            Raise(nameof(Percent));
        }
        if (_choice?.Period is { } period)
        {
            Period = Periods.FirstOrDefault(p => p.Value == period);
        }
        if (_choice?.Rules is { Count: > 0 } rules)
        {
            (Operator1, Value1) = Field(rules[0]);
            (Operator2, Value2) = rules.Count > 1 ? Field(rules[1]) : (null, "");
            Either = rules.Count > 1 && !_choice.And;
        }

        (Option<string>?, string) Field(FilterRule rule) => StepText.Parts(rule) is var (op, value) ? (Operators.FirstOrDefault(o => o.Value == op), value) : default;
    }

    private void Take(FilterContent content)
    {
        _read = content;
        _values = [.. content.Values.Select(v => new FilterItem(v.Text, v.Shown))];
        if (content.HasBlanks)
        {
            _values.Add(new FilterItem(Loc.Get("Filter_Blank"), content.BlanksShown, true));
        }
        // What has been opened stays open.
        var open = _years.SelectMany(y => y.Children.Prepend(y)).Where(i => i.IsOpen).Select(i => i.Part).ToHashSet();
        _years = [];
        var culture = Loc.Instance.Texts.Culture;
        FilterItem? year = null, month = null;
        foreach (var day in content.Days)
        {
            var (y, m, d) = Serial.Date(day.Serial);
            if (year?.Part!.Value.Year != y)
            {
                year = new FilterItem("", true) { Text = y.ToString(culture), Name = y.ToString(culture), Part = new DayPart(y), Folded = ShowItems };
                _years.Add(year);
                month = null;
            }
            if (month?.Part!.Value.Month != m)
            {
                var name = culture.DateTimeFormat.GetMonthName(m);
                month = new FilterItem("", true) { Text = name, Name = new DateTime(y, m, 1).ToString("Y", culture), Part = new DayPart(y, m), Parent = year, Folded = ShowItems };
                year.Children.Add(month);
            }
            // The 0th of January 1900 is a day only Excel knows.
            var full = d == 0 ? $"{y}. {m}. {d}." : new DateTime(y, m, y == 1900 && m == 2 && d == 29 ? 28 : d).ToString("D", culture);
            month.Children.Add(new FilterItem("", day.Shown) { Text = culture.TwoLetterISOLanguageName == "hu" ? d + "." : d.ToString(culture), Name = full, Part = new DayPart(y, m, d), Parent = month });
        }
        SumDays();
        foreach (var item in _years.SelectMany(y => y.Children.Prepend(y)).Where(i => open.Contains(i.Part) || _years.Count == 1 && i.Parent is null).ToList())
        {
            // With one year there is nothing to choose in it but its months.
            item.IsOpen = true;
        }
        Colors = [.. content.Colors.Select(c => new ColorItem(c))];
        foreach (var name in new[] { nameof(Colors), nameof(HasNumbers), nameof(HasDays), nameof(NowText) })
        {
            Raise(name);
        }
    }

    private void SumDays() => _years.ForEach(y => y.Children.ForEach(m => m.Sum()));

    private bool Fits(FilterItem i)
    {
        bool Has(string text) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, _search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        return Has(i.Name) || i.Part is { Month: { } m, Day: >= 1 and var d } p && DateTime.DaysInMonth(p.Year, m) >= d && Has(new DateTime(p.Year, m, d).ToString("d", Loc.Instance.Texts.Culture));
    }

    private void ShowItems()
    {
        // Searching gives single days, wherever they are.
        List<FilterItem> all = _search.Length > 0 ? [.. Leaves.Where(Fits).Select(i => i.Part is null ? i : Alone(i))] : [.. _years.SelectMany(Opened), .. _values];
        Items = [.. all.Take(MostShown)];
        MoreText = all.Count > MostShown ? Loc.F("Filter_More", all.Count - MostShown) : null;
        Raise(nameof(Items));
        Raise(nameof(MoreText));

        static IEnumerable<FilterItem> Opened(FilterItem i) => i.IsOpen ? i.Children.SelectMany(Opened).Prepend(i) : [i];

        static FilterItem Alone(FilterItem day)
        {
            // With its whole name; what is ticked is ticked on the day itself.
            var shown = new FilterItem(day.Name, day.IsOn) { Name = day.Name };
            shown.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FilterItem.IsOn) && day.IsOn != shown.IsOn)
                {
                    day.SetQuietly(shown.IsOn);
                    day.Parent?.Sum();
                }
            };
            return shown;
        }
    }

    private void SetAll(bool on)
    {
        foreach (var i in _search.Length == 0 ? Leaves : Leaves.Where(Fits))
        {
            i.SetQuietly(on);
        }
        SumDays();
        if (_search.Length > 0)
        {
            ShowItems();
        }
    }

    // ---- Filtering ----

    private void Apply()
    {
        if (Leaves.All(i => i.IsOn == true))
        {
            Set(null);
            return;
        }
        // Whole years and months as such: what is added to them later is shown as well.
        static IEnumerable<FilterItem> Chosen(FilterItem i) => i.IsOn == true || i.IsOn is null && !i.IsParent ? [i] : i.IsOn is null ? i.Children.SelectMany(Chosen) : [];
        var days = new List<DayPart>();
        foreach (var item in _years.SelectMany(Chosen))
        {
            var part = item.Part!.Value;
            // Of a day of which the file shows only some hours these stay.
            days.AddRange(item.IsOn == true ? [part] : _choice?.Days?.Where(d => d.Hour is not null && d.Year == part.Year && d.Month == part.Month && d.Day == part.Day) ?? []);
        }
        Set(new FilterChoice { Values = [.. _values.Where(i => i.IsOn == true && !i.IsBlank).Select(i => i.Text)], Days = days.Count > 0 ? days : null, Blanks = _values.Exists(i => i.IsBlank && i.IsOn == true) });
    }

    private void ApplyRules()
    {
        static FilterRule Rule(string op, string value) => op switch
        {
            "begins" => new FilterRule("equal", value + "*"),
            "ends" => new FilterRule("equal", "*" + value),
            "contains" => new FilterRule("equal", "*" + value + "*"),
            "lacks" => new FilterRule("notEqual", "*" + value + "*"),
            _ => new FilterRule(op, value),
        };
        var rules = new List<FilterRule> { Rule(Operator1!.Value, Value1) };
        if (Operator2?.Value.Length > 0 && Value2.Length > 0)
        {
            rules.Add(Rule(Operator2.Value, Value2));
        }
        Set(new FilterChoice { Rules = rules, And = !Either });
    }

    private void ApplyTop()
    {
        var percent = Percent?.Value == true;
        if (!int.TryParse(Count.Trim().TrimEnd('%', '.').Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count < 1 || count > (percent ? 100 : TopChoice.Most))
        {
            Book.Shell.ShowToast(Loc.F("Filter_WrongCount", percent ? 100 : TopChoice.Most));
            return;
        }
        Set(new FilterChoice { Top = new TopChoice(count, Smallest?.Value == true, percent) });
    }

    private void Set(FilterChoice? choice)
    {
        if (Editor.FilterAt(_sheet, _row, _col) is not { } f || !Book.Do(() => Editor.SetFilter(_sheet, f.Area, f.Table, f.Column, choice)))
        {
            return;
        }
        var area = Editor.FilterAt(_sheet, _row, _col)?.Area ?? f.Area;
        // An area may reach far below the list: only as far as something is written there are rows to count.
        var total = Math.Min(area.Row2, _sheet.UsedArea.Row2) - area.Row1;
        var shown = Enumerable.Range(area.Row1 + 1, Math.Max(0, total)).Count(r => !_sheet.Cells.Props(r).Hidden);
        Book.Shell.ShowToast(choice is null ? Loc.Get("Filter_Cleared") : Loc.F("Filter_Shown", shown, total));
        if (choice is null)
        {
            _search = "";
            Raise(nameof(Search));
        }
        Read();
    }

    private void Sort(bool descending)
    {
        if (Editor.FilterAt(_sheet, _row, _col) is { } f)
        {
            Book.Do(() => Editor.Sort(_sheet, f.Area, [new SortKey(f.Column, descending)], header: true));
        }
    }

    public override void SheetChanged() => Book.ClosePanel();

    public override void ContentChanged()
    {
        if (!Book.Book.Sheets.Contains(_sheet) || Editor.FilterAt(_sheet, _row, _col) is null || Editor.Shown(_sheet, _row, _col) != _header)
        {
            // The filter has gone, or another column has come into this place.
            Book.ClosePanel();
            return;
        }
        var was = (_choice, NowText);
        var now = ReadContent();
        if (now.Values.SequenceEqual(_read.Values) && now.Days.SequenceEqual(_read.Days) && now.Colors.SequenceEqual(_read.Colors) && (now.HasBlanks, now.BlanksShown) == (_read.HasBlanks, _read.BlanksShown) && was.NowText == NowText)
        {
            return;
        }
        // The cells or the filter have changed (by undoing, for example); what has been ticked here since stays ticked.
        static (string, DayPart?) Key(FilterItem i) => (i.IsBlank ? "" : i.Part is null ? i.Text : "", i.Part);
        var before = _read.Days.ToDictionary(d => Serial.Date(d.Serial), d => d.Shown);
        var ticked = new Dictionary<(string, DayPart?), bool?>();
        foreach (var (item, read) in _values.Zip(_read.Values.Select(v => v.Shown).Append(_read.BlanksShown)).Where(x => x.First.IsOn != x.Second))
        {
            ticked[Key(item)] = item.IsOn;
        }
        foreach (var item in _years.SelectMany(y => y.Leaves).Where(i => i.Part is { } p && before.TryGetValue((p.Year, p.Month!.Value, p.Day!.Value), out var shown) && shown != i.IsOn))
        {
            ticked[Key(item)] = item.IsOn;
        }
        Take(now);
        foreach (var item in Leaves)
        {
            if (ticked.TryGetValue(Key(item), out var on))
            {
                item.SetQuietly(on);
            }
        }
        SumDays();
        ShowItems();
    }
}

/// <summary>The names of days that go along with the calendar.</summary>
public static class PeriodText
{
    /// <summary>What the panel offers, the most usual ones first.</summary>
    public static IReadOnlyList<string> Offered { get; } =
    [
        "today", "yesterday", "tomorrow", "thisWeek", "lastWeek", "nextWeek", "thisMonth", "lastMonth", "nextMonth", "thisQuarter", "lastQuarter", "nextQuarter", "thisYear", "lastYear", "nextYear", "yearToDate", .. DayPeriod.Seasons,
    ];

    public static string Of(string period) => DayPeriod.Season(period) is not var (first, _) ? Loc.Get("Period_" + period)
        : period[0] == 'Q' ? Loc.F("Period_Quarter", (first + 2) / 3) : Loc.F("Period_Month", Loc.Instance.Texts.Culture.DateTimeFormat.GetMonthName(first));
}
