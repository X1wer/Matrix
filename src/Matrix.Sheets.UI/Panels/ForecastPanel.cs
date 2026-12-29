// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>How the length of what comes again is found.</summary>
public enum SeasonBy
{
    Itself,
    None,
    Own,
}

/// <summary>
/// Looking ahead: how a list would go on. It says that this is an estimate, how certain it is, and what is wrong with the list; the result gets onto a new sheet, with a chart.
/// </summary>
public sealed class ForecastPanel : PanelViewModel
{
    private const int MostShown = 6;

    private ForecastList? _list;
    private int? _times;
    private int _values = -1;
    private string _ahead = "";
    private bool _isAheadGiven;
    private SeasonBy _by;
    private string _season = "";
    private double _certainty = .95;
    private bool _gapsAreZero;
    private bool _sum;
    private int _suggested;
    private long _known = -1;

    public ForecastPanel(WorkbookViewModel book)
        : base(book, "Forecast_Title")
    {
        MakeCommand = new RelayCommand(Make, () => View is not null);
        Find();
    }

    public override bool StartsAtTop => true;

    public override bool ShowsTop => true;

    public ICommand MakeCommand { get; }

    public override ICommand? DefaultCommand => MakeCommand;

    // ---- The list ----

    public bool HasList => _list is not null;

    /// <summary>Why there is nothing to look ahead with.</summary>
    public string? NoList { get; private set; }

    public string ListText => _list is { } l ? Loc.F("Forecast_List", CellWords.Place(Book.Sheet, l.Sheet, l.Data)) : "";

    private void Find()
    {
        if (!Book.IsWorksheet)
        {
            (_list, NoList) = (null, Loc.Get("refused.notWorksheet"));
            Work();
            return;
        }
        var (sheet, area) = (Book.Sheet, Book.Place.Area);
        try
        {
            if (Book.FindOut(() => Editor.ForecastListAt(sheet, area)) is not { } list)
            {
                return;
            }
            var isSame = _list is { } old && old.Sheet == list.Sheet && old.Data.TopLeft == list.Data.TopLeft && old.Data.Cols == list.Data.Cols;
            _list = list;
            NoList = null;
            if (!isSame || !list.Values.Contains(_values) || _times is { } t && !list.Times.Contains(t))
            {
                var active = Book.Place.Active.Col;
                _values = list.Values.Contains(active) ? active : list.Values.FirstOrDefault(c => !list.Times.Contains(c), list.Values[0]);
                _times = list.Times.FirstOrDefault(c => c != _values, -1) is >= 0 and var found ? found : null;
                (_by, _isAheadGiven, _gapsAreZero) = (SeasonBy.Itself, false, false);
                _season = "";
            }
        }
        catch (EditRefusedException e)
        {
            if (_list is { } old && Editor.Book.Sheets.Contains(old.Sheet) && _known == Editor.Book.History.Position)
            {
                // A click beside the list does not take it away.
                return;
            }
            (_list, NoList) = (null, WorkbookViewModel.Said(e));
        }
        Work();
    }

    private string NameOf(int col) => _list!.Names.GetValueOrDefault(col) is { Length: > 0 } name ? $"{CellWords.Short(name, 40)} ({A1.Col(col)})" : Loc.F("Forecast_Column", A1.Col(col));

    public IReadOnlyList<Option<int>> ValueChoices => _list is { } l ? [.. l.Values.Select(c => new Option<int>(c, NameOf(c)))] : [];

    public Option<int>? Value
    {
        get => ValueChoices.FirstOrDefault(c => c.Value == _values);
        set
        {
            if (value is not null && value.Value != _values)
            {
                _values = value.Value;
                if (_times == _values)
                {
                    _times = null;
                }
                Work();
            }
        }
    }

    public IReadOnlyList<Option<int>> TimeChoices => _list is { } l ? [.. l.Times.Where(c => c != _values).Select(c => new Option<int>(c, NameOf(c))), new Option<int>(-1, Loc.Get("Forecast_NoTimes"))] : [];

    public Option<int>? Time
    {
        get => TimeChoices.FirstOrDefault(c => c.Value == (_times ?? -1));
        set
        {
            if (value is not null && value.Value != (_times ?? -1))
            {
                _times = value.Value < 0 ? null : value.Value;
                Work();
            }
        }
    }

    // ---- How far, and how ----

    /// <summary>So many steps, as typed.</summary>
    public string Ahead
    {
        get => _ahead;
        set
        {
            if (Set(ref _ahead, value))
            {
                _isAheadGiven = true;
                Work();
            }
        }
    }

    public IReadOnlyList<Option<SeasonBy>> SeasonChoices =>
    [
        new(SeasonBy.Itself, _suggested > 1 ? Loc.F("Forecast_SeasonSeen", _suggested) : Loc.Get("Forecast_SeasonNotSeen")), new(SeasonBy.None, Loc.Get("Forecast_SeasonNone")), new(SeasonBy.Own, Loc.Get("Forecast_SeasonOwn")),
    ];

    public Option<SeasonBy>? Season
    {
        get => SeasonChoices.FirstOrDefault(c => c.Value == _by);
        set
        {
            if (value is not null && value.Value != _by)
            {
                _by = value.Value;
                if (_by == SeasonBy.Own && _season.Length == 0)
                {
                    _season = (_suggested > 1 ? _suggested : 12).ToString(CultureInfo.InvariantCulture);
                }
                Work();
            }
        }
    }

    public bool IsOwnSeason => _by == SeasonBy.Own;

    public string SeasonText
    {
        get => _season;
        set
        {
            if (Set(ref _season, value))
            {
                Work();
            }
        }
    }

    public IReadOnlyList<Option<double>> CertaintyChoices => [new(.8, Loc.F("Forecast_Sure", 80)), new(.9, Loc.F("Forecast_Sure", 90)), new(.95, Loc.F("Forecast_Sure", 95)), new(.99, Loc.F("Forecast_Sure", 99))];

    public Option<double>? Certainty
    {
        get => CertaintyChoices.FirstOrDefault(c => c.Value == _certainty);
        set
        {
            if (value is not null && value.Value != _certainty)
            {
                _certainty = value.Value;
                Work();
            }
        }
    }

    // ---- What is wrong with the list ----

    public bool HasGaps { get; private set; }

    public bool GapsAreZero
    {
        get => _gapsAreZero;
        set
        {
            if (Set(ref _gapsAreZero, value))
            {
                Work();
            }
        }
    }

    public bool GapsAreBetween
    {
        get => !_gapsAreZero;
        set => GapsAreZero = !value;
    }

    public bool HasRepeats { get; private set; }

    public bool IsSum
    {
        get => _sum;
        set
        {
            if (Set(ref _sum, value))
            {
                Work();
            }
        }
    }

    public bool IsMean
    {
        get => !_sum;
        set => IsSum = !value;
    }

    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    // ---- What comes out ----

    internal ForecastView? View { get; private set; }

    public bool HasView => View is not null;

    public string ResultText { get; private set; } = "";

    public IReadOnlyList<SummaryLine> Lines { get; private set; } = [];

    public string? More { get; private set; }

    private ForecastPlan? _plan;

    private void Work()
    {
        _known = Editor.Book.History.Position;
        (View, _plan, More, Lines, Warnings) = (null, null, null, [], []);
        ResultText = "";
        if (_list is not { } list)
        {
            (HasGaps, HasRepeats) = (false, false);
            RaiseAll();
            return;
        }
        var ahead = 0;
        if (_isAheadGiven && !(int.TryParse(_ahead.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ahead) && ahead is >= 1 and <= ForecastPlan.MostAhead))
        {
            ResultText = Loc.F("Forecast_AheadWrong", ForecastPlan.MostAhead);
            RaiseAll();
            return;
        }
        var season = 0;
        if (_by == SeasonBy.Own && !(int.TryParse(_season.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out season) && season is >= 2 and <= Smoothing.LongestSeason))
        {
            ResultText = Loc.F("Forecast_SeasonWrong", Smoothing.LongestSeason);
            RaiseAll();
            return;
        }
        var plan = new ForecastPlan(list.Sheet, list.Data with { Col1 = _values, Col2 = _values }, _times, Math.Max(1, ahead), season, _certainty, _sum) { GapsAreZero = _gapsAreZero };
        try
        {
            var (by, given) = (_by, _isAheadGiven);
            var found = Book.FindOut(() =>
            {
                var seen = Editor.SuggestSeason(plan);
                var used = by == SeasonBy.Itself ? plan with { Season = seen > 1 ? seen : 0 } : plan;
                if (!given)
                {
                    // As far as it comes again, or a quarter of what is known.
                    var count = Math.Min(plan.Values.Rows, list.Sheet.UsedArea.Row2 - plan.Values.Row1 + 1);
                    used = used with { Ahead = used.Season > 1 ? Math.Min(used.Season, ForecastPlan.MostAhead) : Math.Clamp(count / 4, 3, 30) };
                }
                return new Answer(used, seen, Editor.LookAhead(used));
            });
            if (found is null)
            {
                return;
            }
            (_plan, _suggested, View) = (found.Plan, found.Suggested, found.View);
            if (!given)
            {
                _ahead = found.Plan.Ahead.ToString(CultureInfo.InvariantCulture);
            }
        }
        catch (EditRefusedException e)
        {
            ResultText = WorkbookViewModel.Said(e);
            RaiseAll();
            return;
        }
        Tell(list, _plan, View);
        RaiseAll();
    }

    private sealed record Answer(ForecastPlan Plan, int Suggested, ForecastView View);

    private void Tell(ForecastList list, ForecastPlan plan, ForecastView view)
    {
        var format = NumberFormat.For(Editor.ForecastFormat(plan));
        string Number(double v) => format.Format(v, list.Sheet.Book.Culture, list.Sheet.Book.Date1904).Text.Trim();
        string Moment(double v) => plan.Times is { } times ? NumberFormat.For(list.Sheet.Book.Styles[list.Sheet.StyleAt(plan.Values.Row1, times)].Format).Format(v, list.Sheet.Book.Culture, list.Sheet.Book.Date1904).Text.Trim() : Loc.F("Forecast_Step", NumberFormat.General(v, list.Sheet.Book.Culture));
        ResultText = Loc.F("Forecast_Result", view.Next.Count, (_certainty * 100).ToString("0.#", list.Sheet.Book.Culture));
        Lines = [.. view.Next.Take(MostShown).Select(n => new SummaryLine(Moment(n.Time), Loc.F("Forecast_Line", Number(n.Value), Number(n.Low), Number(n.High))))];
        More = view.Next.Count > MostShown ? Loc.F("Trace_More", view.Next.Count - MostShown) : null;
        (HasGaps, HasRepeats) = (view.Gaps > 0, view.Repeats > 0);
        var warnings = new List<string>();
        if (view.IsShort)
        {
            warnings.Add(Loc.F("Forecast_Short", view.Count));
        }
        if (plan.Season > 1 && view.Season <= 1)
        {
            warnings.Add(Loc.F("Forecast_SeasonUnused", plan.Season));
        }
        else if (plan.Season > 1 && view.Known.Count < 2 * plan.Season)
        {
            warnings.Add(Loc.F("Forecast_SeasonShort", plan.Season));
        }
        if (view.IsStraight)
        {
            warnings.Add(Loc.Get("Forecast_Straight"));
        }
        if (view.LeftOut > 0)
        {
            warnings.Add(Loc.F("Forecast_LeftOut", view.LeftOut));
        }
        if (view.Gaps > 0)
        {
            warnings.Add(Loc.F("Forecast_Gaps", view.Gaps));
        }
        if (view.Repeats > 0)
        {
            warnings.Add(Loc.F("Forecast_Repeats", view.Repeats));
        }
        Warnings = warnings;
    }

    private void Make()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        if (_known != Editor.Book.History.Position)
        {
            Find();
        }
        if (_plan is not { } plan)
        {
            return;
        }
        Sheet? made = null;
        if (Book.Do(() => made = Editor.MakeForecast(plan, Loc.Get("Forecast_Sheet"))))
        {
            Book.ClosePanel();
            Book.GoTo(made!, Area.Of(0, 0));
            Book.FitNumbers(Editor.NumbersOfForecast(made!));
            Book.Shell.ShowToast(Loc.F("Forecast_Done", made!.Name));
        }
    }

    // ---- The sheet changes under the panel ----

    public override void PlaceChanged()
    {
        if (_list is null || _list.Sheet != Book.Sheet || !(_list.Data with { Row1 = Math.Max(0, _list.Data.Row1 - 1) }).Contains(Book.Place.Area))
        {
            Find();
        }
    }

    public override void ContentChanged()
    {
        if (_known == Editor.Book.History.Position)
        {
            return;
        }
        Find();
    }

    public override void LanguageChanged() => Work();
}
