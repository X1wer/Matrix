// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A bar of a waterfall that can be made a sum.</summary>
public sealed class TotalChoice(ChartPanel panel, int point, string text) : ObservableObject
{
    private bool _on;

    public int Point { get; } = point;

    public string Text { get; } = text;

    public bool IsOn
    {
        get => _on;
        set
        {
            if (Set(ref _on, value))
            {
                panel.TickTotals();
            }
        }
    }

    internal void Read(bool on)
    {
        if (_on != on)
        {
            _on = on;
            Raise(nameof(IsOn));
        }
    }

    public override string ToString() => Text;
}

/// <summary>
/// What belongs to one series only: its marks, an axis of its own, the line that shows where it is going; and what only histograms
/// and waterfalls have. A number that is typed counts with Enter, or when one goes on to something else.
/// </summary>
public sealed partial class ChartPanel
{
    private const int MostTotals = 60;

    private bool _seriesOpen;
    private int _series;
    private bool _readingTotals;
    private string _forward = "", _count = "", _binNumber = "", _under = "", _over = "";
    private (string Forward, string Count) _keptTrend = ("", "");
    private (string Number, string Under, string Over) _keptBins = ("", "", "");
    private string? _seriesProblem;

    // ---- One series ----

    public ICommand SeriesCommand => field ??= new RelayCommand(() => IsSeriesOpen = !IsSeriesOpen);

    public bool IsSeriesOpen
    {
        get => _seriesOpen;
        set
        {
            _seriesOpen = value;
            Raise();
            Raise(nameof(SeriesButton));
        }
    }

    public string SeriesButton => Loc.Get(_seriesOpen ? "Chart_SeriesLess" : "Chart_SeriesMore");

    /// <summary>There is something to be set for a single series.</summary>
    public bool HasSeries => CanMark || CanTrend || CanErrors;

    public IReadOnlyList<Option<int>> AllSeries { get; private set; } = [];

    public bool HasManySeries => AllSeries.Count > 1;

    public Option<int>? SeriesOf
    {
        get => AllSeries.FirstOrDefault(s => s.Value == _series);
        set
        {
            if (value is not null && value.Value != _series)
            {
                CommitSeries();
                _series = value.Value;
                ForgetTrend();
                ForgetErrors();
                Read();
            }
        }
    }

    private (ChartGroup Group, ChartSeries Series)? Now => Chart is { } c ? c.Groups.SelectMany(g => g.Series.Select(s => (Group: g, Series: s))).Where(p => p.Series.Index == _series).Select(p => ((ChartGroup, ChartSeries)?)p).FirstOrDefault() : null;

    /// <summary>Columns, lines, areas and points can stand in one chart, and lying bars with lines and areas.</summary>
    public bool CanMark => Chart is { } c && Editor.MarksOf(c).Count > 0 && c.Groups.Sum(g => g.Series.Count) > 1;

    public IReadOnlyList<Option<ChartKind>> Marks => Chart is { } c ? [.. Editor.MarksOf(c).Select(k => new Option<ChartKind>(k, Loc.Get("ChartMark_" + k)))] : [];

    /// <summary>Among lying bars everything else has axes of its own anyway.</summary>
    public bool CanOwnAxis => CanMark && Chart is { } c && !c.Groups.Any(g => g.Kind == ChartKind.Bar);

    public Option<ChartKind>? Mark
    {
        get => Now is { } n ? Marks.FirstOrDefault(m => m.Value == n.Group.Kind) : null;
        set
        {
            if (value is not null && Now is { } n && value.Value != n.Group.Kind)
            {
                ChangeAndTell((s, d) => Editor.SetChartSeries(s, d, _series, value.Value, OwnAxis));
            }
        }
    }

    /// <summary>Its numbers stand at the right side. Columns would lie over the others there, so it becomes a line.</summary>
    public bool OwnAxis
    {
        get => CanOwnAxis && Now is { } n && Chart is { } c && c.AxesOf(n.Group) is { } own && c.Groups.Any(g => c.AxesOf(g)!.Value.Value.Id != own.Value.Id && !c.AxesOf(g)!.Value.Along.IsHidden) && own.Along.IsHidden;
        set
        {
            if (value != OwnAxis && Now is { } n)
            {
                Change((s, d) => Editor.SetChartSeries(s, d, _series, value && n.Group.Kind == ChartKind.Column ? ChartKind.Line : n.Group.Kind, value));
                RaiseAll();
            }
        }
    }

    // ---- Where it is going ----

    public bool CanTrend => Chart is { IsNewer: false } && Now is { Group.CanHaveTrend: true };

    private ChartTrend? Trend => Now?.Series.Trends.FirstOrDefault();

    public IReadOnlyList<Option<TrendKind?>> Trends => [new(null, Loc.Get("Trend_None")), .. Enum.GetValues<TrendKind>().Select(k => new Option<TrendKind?>(k, Loc.Get("Trend_" + k)))];

    public Option<TrendKind?>? TrendOf
    {
        get => Trends.First(t => t.Value == Trend?.Kind);
        set
        {
            if (value is not null && value.Value != Trend?.Kind)
            {
                // What has been chosen beside it stays where it means something.
                SetTrend(value.Value is { } kind ? (Trend ?? new ChartTrend(kind)) with { Kind = kind, Name = null } : null);
            }
        }
    }

    public string TrendUse => Trend is { } t ? Loc.Get("TrendUse_" + t.Kind) : "";

    public bool HasTrend => Trend is not null;

    public bool CanGoOn => Trend is { Kind: not TrendKind.Average };

    /// <summary>A curve has bends, an average has a length.</summary>
    public string? CountText => Trend?.Kind switch { TrendKind.Polynomial => Loc.Get("Trend_Order"), TrendKind.Average => Loc.Get("Trend_Period"), _ => null };

    public string TrendForward { get => _forward; set => Set(ref _forward, value); }

    public string TrendCount { get => _count; set => Set(ref _count, value); }

    public bool TrendWords
    {
        get => Trend is { ShowsEquation: true } or { ShowsFit: true };
        set
        {
            if (Trend is { } t && value != TrendWords)
            {
                SetTrend(t with { ShowsEquation = value, ShowsFit = value });
            }
        }
    }

    public string? SeriesProblem { get => _seriesProblem; private set => Set(ref _seriesProblem, value); }

    private void SetTrend(ChartTrend? trend)
    {
        ForgetTrend();
        Change((s, d) => Editor.SetChartTrend(s, d, _series, trend));
    }

    /// <summary>Some of the points cannot be on such a line: below zero there is no logarithm.</summary>
    public bool IsTrendMissing => Trend is { } t && _info?.Chart?.Data.Series.FirstOrDefault(s => s.Series.Index == _series) is { } data
        && TrendFit.Of(t, [.. data.Values.Select((v, i) => (data.X.Count > i ? data.X[i] ?? double.NaN : i + 1.0, v))]) is null;

    // ---- Histograms ----

    private enum BinWay { Automatic, Width, Count }

    public bool HasBins => Chart?.Groups[0] is { Kind: ChartKind.Histogram, Bins.ByName: false };

    private ChartBins Bins => Chart?.Groups[0].Bins ?? new ChartBins();

    private int? _wayWanted;

    private BinWay Way => _wayWanted is { } w ? (BinWay)w : Bins.Width is not null ? BinWay.Width : Bins.Count is not null ? BinWay.Count : BinWay.Automatic;

    public IReadOnlyList<Option<int>> BinWays => [.. Enum.GetValues<BinWay>().Select(w => new Option<int>((int)w, Loc.Get("Bins_" + w)))];

    public Option<int>? BinWayOf
    {
        get => BinWays[(int)Way];
        set
        {
            if (value is null || value.Value == (int)Way)
            {
                return;
            }
            _wayWanted = value.Value;
            if (Way == BinWay.Automatic)
            {
                (_binNumber, _keptBins.Number) = ("", "");
                Change((s, d) => Editor.SetChartBins(s, d, Bins with { Width = null, Count = null }));
                _wayWanted = null;
            }
            else
            {
                // A number to begin with: what there is now.
                var steps = _info?.Chart?.Data.Series[0].Steps ?? [];
                var width = steps.FirstOrDefault(s => double.IsFinite(s.From) && double.IsFinite(s.To)) is { To: var to, From: var from } && to > from ? to - from : 1;
                _binNumber = Way == BinWay.Count ? Math.Max(1, steps.Count).ToString(Book.Book.Culture) : Written(Math.Round(width, 10));
                _keptBins.Number = "";
                CommitSeries();
            }
            RaiseAll();
        }
    }

    public bool HasBinNumber => HasBins && Way != BinWay.Automatic;

    public string BinNumberText => Loc.Get(Way == BinWay.Count ? "Bins_CountText" : "Bins_WidthText");

    public string BinNumber { get => _binNumber; set => Set(ref _binNumber, value); }

    public string BinUnder { get => _under; set => Set(ref _under, value); }

    public string BinOver { get => _over; set => Set(ref _over, value); }

    // ---- Waterfalls ----

    public bool HasTotals => Totals.Count > 0;

    public ObservableCollection<TotalChoice> Totals { get; } = [];

    internal void TickTotals()
    {
        if (!_readingTotals && Chart is { } c)
        {
            // Those there is no room for in the list stay as they are.
            var known = Totals.Select(t => t.Point).ToHashSet();
            HashSet<int> points = [.. Totals.Where(t => t.IsOn).Select(t => t.Point), .. c.Groups[0].Series[0].Totals.Where(p => !known.Contains(p))];
            Change((s, d) => Editor.SetChartTotals(s, d, points));
        }
    }

    // ---- Reading and writing ----

    private string Written(double? v) => v?.ToString("G12", Book.Book.Culture) ?? "";

    private void ForgetTrend()
    {
        (_forward, _count, _keptTrend, _seriesProblem) = ("", "", ("", ""), null);
    }

    private void ForgetSeries()
    {
        ForgetTrend();
        ForgetErrors();
        (_series, _binNumber, _under, _over, _keptBins, _wayWanted) = (0, "", "", "", ("", "", ""), null);
        Totals.Clear();
    }

    private void ReadSeries(ChartInfo info)
    {
        var data = info.Data;
        AllSeries = [.. data.Series.Where(s => !s.Group.IsShare).Take(MostPaints).Select(s => new Option<int>(s.Series.Index, s.Name))];
        if (AllSeries.Count > 0 && !AllSeries.Any(s => s.Value == _series))
        {
            ForgetTrend();
            _series = AllSeries[0].Value;
        }
        // What is being typed stays.
        var trend = (Forward: Trend is { Forward: > 0 } t ? Written(t.Forward) : "", Count: Trend is { } c ? (c.Kind == TrendKind.Average ? c.Period : c.Order).ToString(Book.Book.Culture) : "");
        if ((_forward, _count) == _keptTrend)
        {
            (_forward, _count) = trend;
        }
        _keptTrend = trend;
        ReadErrors();
        var bins = (Number: Bins.Width is { } w ? Written(w) : Bins.Count?.ToString(Book.Book.Culture) ?? "", Under: Written(Bins.Under), Over: Written(Bins.Over));
        if ((_binNumber, _under, _over) == _keptBins)
        {
            (_binNumber, _under, _over) = bins;
        }
        _keptBins = bins;
        _readingTotals = true;
        List<(int Point, string Text)> points = info.Chart.Groups[0].Kind == ChartKind.Waterfall ? [.. Enumerable.Range(0, Math.Min(MostTotals, data.Series[0].Values.Count)).Where(i => data.Series[0].Values[i] is not null).Select(i => (i, info.NameOfPoint(0, i) is { Length: > 0 } name ? name : Loc.F("Chart_Point", i + 1)))] : [];
        if (!Totals.Select(p => (p.Point, p.Text)).SequenceEqual(points))
        {
            Totals.Clear();
            points.ForEach(p => Totals.Add(new TotalChoice(this, p.Point, p.Text)));
        }
        foreach (var p in Totals)
        {
            p.Read(info.Chart.Groups[0].Series[0].Totals.Contains(p.Point));
        }
        _readingTotals = false;
    }

    private void CommitSeries()
    {
        if (_info is null || _busy)
        {
            return;
        }
        double? Number(string text) => text.Trim().Length == 0 ? null : InputParser.TryNumber(text, Book.Book.Culture, Book.Book.Date1904, out var n) ? n : throw new EditRefusedException("refused.chartNumber", text.Trim());
        int? Whole(string text, int least, int most) => Number(text) is not { } n ? null : n >= least && n <= most && n == Math.Floor(n) ? (int)n : throw new EditRefusedException("refused.chartWhole", least, most);
        string? problem = null;
        void Try(Action change)
        {
            try
            {
                change();
            }
            catch (EditRefusedException e)
            {
                // What was typed stays in the field, to be put right.
                problem = Loc.F(e.Key, e.Args);
            }
        }
        if (Trend is { } t && (_forward.Trim(), _count.Trim()) != _keptTrend)
        {
            Try(() =>
            {
                var forward = Number(_forward) ?? 0;
                if (forward is < 0 or > 1e6)
                {
                    throw new EditRefusedException("refused.chartForward");
                }
                var now = t with { Forward = forward };
                now = t.Kind == TrendKind.Average ? now with { Period = Whole(_count, 2, 255) ?? 2 } : t.Kind == TrendKind.Polynomial ? now with { Order = Whole(_count, 2, 6) ?? 2 } : now;
                (_forward, _count) = _keptTrend = (_forward.Trim(), _count.Trim());
                Change((s, d) => Editor.SetChartTrend(s, d, _series, now));
            });
        }
        if (HasBins && (_binNumber.Trim(), _under.Trim(), _over.Trim()) != _keptBins)
        {
            Try(() =>
            {
                var bins = Bins with { Width = null, Count = null, Under = Number(_under), Over = Number(_over) };
                bins = Way switch
                {
                    BinWay.Width => bins with { Width = Number(_binNumber) },
                    BinWay.Count => bins with { Count = Whole(_binNumber, 1, 500) },
                    _ => bins,
                };
                if (bins.Width <= 0 || bins.Under >= bins.Over)
                {
                    throw new EditRefusedException(bins.Under >= bins.Over ? "refused.chartLimits" : "refused.chartBins", 500);
                }
                (_binNumber, _under, _over) = _keptBins = (_binNumber.Trim(), _under.Trim(), _over.Trim());
                Change((s, d) => Editor.SetChartBins(s, d, bins));
                _wayWanted = null;
            });
        }
        Try(CommitErrors);
        SeriesProblem = problem;
    }
}
