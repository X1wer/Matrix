// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>Error bars, the table below, what a box chart shows, and what of a chart cannot be changed here.</summary>
public sealed partial class ChartPanel
{
    // ---- What stays as it is ----

    /// <summary>The file has something this program keeps, but cannot change or show exactly; null when there is nothing.</summary>
    public string? KeptText => Chart is { Kept.Count: > 0 } c ? Loc.F("Chart_Kept", string.Join(", ", c.Kept.Select(k => Loc.Get("ChartKept_" + k)))) : null;

    /// <summary>Numbers that belong to a group that has parts already are not shown, in Excel either.</summary>
    public string? LeftOutText => _info?.Chart?.Data.Series is [{ Tree: { LeftOut: > 0 } tree }, ..] ? Loc.F("Chart_LeftOut", tree.LeftOut) : null;

    /// <summary>Below zero nothing has a size: such numbers, and texts, are not in the picture.</summary>
    public string? UnseenText => _info?.Chart?.Data.Series is [{ Unseen: > 0 } one, ..] ? Loc.F("Chart_Unseen", one.Unseen) : null;

    // ---- The prices of a stock ----

    /// <summary>The columns in the order in which they are drawn, whatever their headings say now.</summary>
    private List<(PriceRole Role, int Line)> DrawnPrices
    {
        get
        {
            if (Current?.Kind != ChartKind.Stock || Source is not { } s || Chart is not { } c)
            {
                return [];
            }
            var hasVolume = c.Groups[0].Kind == ChartKind.Column;
            PriceRole[] roles = [.. hasVolume ? [PriceRole.Volume] : Array.Empty<PriceRole>(), .. s.Lines.Count - (hasVolume ? 1 : 0) == 3 ? Array.Empty<PriceRole>() : [PriceRole.Open], PriceRole.High, PriceRole.Low, PriceRole.Close];
            return roles.Length == s.Lines.Count ? [.. roles.Zip(s.Lines)] : [];
        }
    }

    public override string? Prices => DrawnPrices is { Count: > 0 } drawn ? Loc.F("Chart_PricesNow", Told(Source!, drawn)) : null;

    /// <summary>What the headings say now, when that is something else than what is drawn; null when they agree.</summary>
    public string? OtherPrices => DrawnPrices is { Count: > 0 } drawn && Source is { IsOfPrices: true } s && !s.Prices.SequenceEqual(drawn) ? Loc.F("Chart_PricesOther", Told(s, s.Prices)) : null;

    public System.Windows.Input.ICommand PricesCommand => field ??= new RelayCommand(() =>
    {
        if (OtherPrices is not null)
        {
            Take(Source!);
        }
    });

    // ---- The table below ----

    public bool CanTable => Chart is { IsNewer: false } c && c.Groups.All(g => g.Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Line or ChartKind.Area or ChartKind.Stock);

    public bool HasBelow
    {
        get => Chart?.Table is not null;
        set
        {
            if (value != HasBelow)
            {
                Change((s, d) => Editor.SetChartTable(s, d, value));
                RaiseAll();
            }
        }
    }

    /// <summary>The chart is too small for the table that is wanted; enlarged it is there.</summary>
    public bool IsTableHidden => HasBelow && _info is { } info && Book.IsWorksheet && Book.SheetView.Grid.PictureOf(info) is { HasNoRoomForTable: true };

    // ---- Boxes ----

    public bool HasBoxes => Chart?.Groups[0].Kind == ChartKind.Box;

    private ChartBox Box => Chart?.Groups[0] is { Kind: ChartKind.Box, Series: [var first, ..] } ? first.Box : ChartBox.Usual;

    private void SetBox(ChartBox box)
    {
        if (HasBoxes && box != Box)
        {
            Change((s, d) => Editor.SetChartBox(s, d, box));
        }
    }

    public bool BoxOutliers { get => Box.Outliers; set => SetBox(Box with { Outliers = value }); }

    public bool BoxMean { get => Box.Mean; set => SetBox(Box with { Mean = value }); }

    public bool BoxInner { get => Box.Inner; set => SetBox(Box with { Inner = value }); }

    public bool BoxLine { get => Box.MeanLine; set => SetBox(Box with { MeanLine = value }); }

    public IReadOnlyList<Option<bool>> Quarters => [new(false, Loc.Get("Box_Exclusive")), new(true, Loc.Get("Box_Inclusive"))];

    public Option<bool>? QuartersOf
    {
        get => Quarters.First(q => q.Value == Box.Inclusive);
        set
        {
            if (value is not null)
            {
                SetBox(Box with { Inclusive = value.Value });
            }
        }
    }

    // ---- Error bars ----

    private const int NoLine = -1, OtherCells = -2;

    private bool _across;
    private string _amount = "", _keptAmount = "";

    public bool CanErrors => Chart is { IsNewer: false } && Now is { Group.CanHaveErrors: true };

    /// <summary>Points have two numbers, and both of them may be off.</summary>
    public bool HasErrorWays => CanErrors && Now is { Group.Kind: ChartKind.Scatter or ChartKind.Bubble };

    public IReadOnlyList<Option<bool>> ErrorWays => [new(false, Loc.Get("Error_Upright")), new(true, Loc.Get("Error_Across"))];

    public Option<bool>? ErrorWay
    {
        get => ErrorWays[_across && HasErrorWays ? 1 : 0];
        set
        {
            if (value is not null && value.Value != _across)
            {
                CommitSeries();
                _across = value.Value;
                ForgetErrors();
                ReadErrors();
                RaiseAll();
            }
        }
    }

    private bool IsAcross => _across && HasErrorWays;

    private ChartErrors? Error => Now?.Series.Errors.FirstOrDefault(e => e.Across == IsAcross);

    public IReadOnlyList<Option<ErrorKind?>> ErrorKinds => [new(null, Loc.Get("Error_None")), .. Enum.GetValues<ErrorKind>().Where(k => k != ErrorKind.Custom || Error?.Kind == ErrorKind.Custom || CellChoices.Count > 0).Select(k => new Option<ErrorKind?>(k, Loc.Get("Error_" + k)))];

    public Option<ErrorKind?>? ErrorOf
    {
        get => ErrorKinds.FirstOrDefault(k => k.Value == Error?.Kind);
        set
        {
            if (value is null || value.Value == Error?.Kind)
            {
                return;
            }
            ForgetErrors();
            if (value.Value is not { } kind)
            {
                Set(null);
                return;
            }
            var (up, down) = (Error?.Plus ?? true, Error?.Minus ?? true);
            if (kind == ErrorKind.Custom)
            {
                // The first column that is not drawn is most likely the one with the deviations.
                var drawn = Source?.Lines.ToHashSet() ?? [];
                var line = CellChoices.Select(c => c.Value).FirstOrDefault(l => !drawn.Contains(l), CellChoices[0].Value);
                Set(Look(up, down, kind, 0, up ? line : NoLine, down ? line : NoLine));
                return;
            }
            // A number to begin with that can be seen: a tenth of the values, five percent, one deviation.
            var values = _info?.Chart?.Data.Series.FirstOrDefault(s => s.Series.Index == _series) is { } data ? (IsAcross ? data.X : data.Values).OfType<double>().Select(Math.Abs).DefaultIfEmpty(0).Average() : 0;
            Set(new ErrorLook(up, down, kind, kind switch { ErrorKind.Percent => 5, ErrorKind.Fixed when values > 0 => ValueScaleStep(values / 10), _ => 1 }));
        }
    }

    /// <summary>A number people would choose: 1, 2 or 5 with noughts.</summary>
    private static double ValueScaleStep(double v)
    {
        var power = Math.Pow(10, Math.Floor(Math.Log10(v)));
        return double.Parse((power * (v / power >= 5 ? 5 : v / power >= 2 ? 2 : 1)).ToString("G3", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);
    }

    public bool HasErrors => Error is not null;

    public string ErrorUse => Error is { } e ? Loc.Get("ErrorUse_" + e.Kind) : "";

    /// <summary>Which number belongs to the chosen way; null where there is none.</summary>
    public string? AmountText => Error?.Kind switch { ErrorKind.Fixed => Loc.Get("Error_Amount"), ErrorKind.Percent => Loc.Get("Error_AmountPercent"), ErrorKind.Deviation => Loc.Get("Error_AmountDeviation"), _ => null };

    public string ErrorAmount { get => _amount; set => Set(ref _amount, value); }

    private enum ErrorEnds { Both, Up, Down }

    /// <summary>Where the numbers of their own come from, the two columns say that.</summary>
    public bool HasErrorEnds => Error is { Kind: not ErrorKind.Custom };

    public IReadOnlyList<Option<int>> ErrorEndsAll => [.. Enum.GetValues<ErrorEnds>().Select(e => new Option<int>((int)e, Loc.Get((IsAcross ? "ErrorEndsAcross_" : "ErrorEnds_") + e)))];

    public Option<int>? ErrorEndsOf
    {
        get => ErrorEndsAll[Error is { } e ? e.Plus && e.Minus ? 0 : e.Plus ? 1 : 2 : 0];
        set
        {
            if (value is not null && Error is { Kind: not ErrorKind.Custom } e && value.Value != ErrorEndsOf!.Value)
            {
                Set(new ErrorLook(value.Value != (int)ErrorEnds.Down, value.Value != (int)ErrorEnds.Up, e.Kind, e.Amount));
            }
        }
    }

    // ---- Numbers of their own ----

    public bool HasErrorCells => Error is { Kind: ErrorKind.Custom };

    /// <summary>The columns of the list the chart is made of; any of them can hold the deviations.</summary>
    private List<Option<int>> CellChoices => Everything is not { } all ? [] : [.. all.Lines.Where(l => all.AreaOf(l) is not null).Take(60).Select(l => new Option<int>(l, all.TitleOf(l) ?? Loc.F(all.InRows ? "Chart_RowNamed" : "Chart_ColNamed", all.PlaceOf(l))))];

    /// <summary>Which column a list of numbers is; one the panel cannot name when they are from somewhere else.</summary>
    private int LineOf(System.Xml.Linq.XElement? holder)
    {
        if (holder is null)
        {
            return NoLine;
        }
        return Everything is { } all && ChartSource.CellsOf(holder, _of!.Value.Sheet) is var (sheet, area) && sheet == all.Sheet && all.Lines.FirstOrDefault(l => all.AreaOf(l) == area, NoLine) is >= 0 and var line ? line : OtherCells;
    }

    private IReadOnlyList<Option<int>> CellsFor(System.Xml.Linq.XElement? holder) =>
        [new(NoLine, Loc.Get("Error_NoCells")), .. CellChoices, .. LineOf(holder) == OtherCells ? new[] { new Option<int>(OtherCells, ChartSource.CellsOf(holder!, _of!.Value.Sheet) is var (on, area) ? $"{on.Name}: {A1.Range(area)}" : Loc.Get("Chart_ManyPlaces")) } : []];

    public IReadOnlyList<Option<int>> PlusCells => CellsFor(Error?.PlusXml);

    public IReadOnlyList<Option<int>> MinusCells => CellsFor(Error?.MinusXml);

    private int PlusLine => Error is { Plus: true } e ? LineOf(e.PlusXml) : NoLine;

    private int MinusLine => Error is { Minus: true } e ? LineOf(e.MinusXml) : NoLine;

    public Option<int>? PlusOf { get => PlusCells.FirstOrDefault(c => c.Value == PlusLine); set => SetCells(value, true); }

    public Option<int>? MinusOf { get => MinusCells.FirstOrDefault(c => c.Value == MinusLine); set => SetCells(value, false); }

    private void SetCells(Option<int>? value, bool plus)
    {
        if (value is null || Error is not { Kind: ErrorKind.Custom } || value.Value == (plus ? PlusLine : MinusLine) || value.Value == OtherCells)
        {
            return;
        }
        var (up, down) = plus ? (value.Value, MinusLine) : (PlusLine, value.Value);
        if (up == NoLine && down == NoLine)
        {
            // Neither up nor down: there are no bars any more.
            Set(null);
            return;
        }
        Set(Look(up != NoLine, down != NoLine, ErrorKind.Custom, 0, up, down));
    }

    private ErrorLook Look(bool up, bool down, ErrorKind kind, double amount, int plus, int minus)
    {
        Area? AreaOf(int line) => line < 0 ? null : Everything!.AreaOf(line);
        // Numbers from somewhere else, or typed ones, stay just as they are.
        return new ErrorLook(up, down, kind, amount, Everything?.Sheet.Name, AreaOf(plus), AreaOf(minus)) { KeepsPlus = plus == OtherCells, KeepsMinus = minus == OtherCells };
    }

    private string From(string way) => Loc.F(Everything is { InRows: true } ? "Error_FromRow" : "Error_FromCol", Loc.Get("ErrorWay_" + way));

    public string PlusText => From(IsAcross ? "Right" : "Up");

    public string MinusText => From(IsAcross ? "Left" : "Down");

    // ---- Reading and writing ----

    private void Set(ErrorLook? look)
    {
        ForgetErrors();
        Change((s, d) => Editor.SetChartErrors(s, d, _series, IsAcross, look));
        RaiseAll();
    }

    private void ForgetErrors() => (_amount, _keptAmount) = ("", "");

    private void ReadErrors()
    {
        // What is being typed stays.
        var now = Error is { Kind: ErrorKind.Fixed or ErrorKind.Percent or ErrorKind.Deviation } e ? Written(e.Amount) : "";
        _amount = _amount == _keptAmount ? now : _amount;
        _keptAmount = now;
    }

    /// <exception cref="EditRefusedException">What has been typed is no number, or none that can be a length.</exception>
    private void CommitErrors()
    {
        if (AmountText is null || Error is not { } e || _amount.Trim() == _keptAmount)
        {
            return;
        }
        if (!InputParser.TryNumber(_amount, Book.Book.Culture, Book.Book.Date1904, out var n))
        {
            throw new EditRefusedException("refused.chartNumber", _amount.Trim());
        }
        // "5%" in a field for percents means five.
        n = e.Kind == ErrorKind.Percent && _amount.Contains('%') ? n * 100 : n;
        if (!(n > 0))
        {
            throw new EditRefusedException("refused.chartErrorSize");
        }
        _amount = _keptAmount = Written(n);
        Change((s, d) => Editor.SetChartErrors(s, d, _series, IsAcross, new ErrorLook(e.Plus, e.Minus, e.Kind, n)));
    }
}
