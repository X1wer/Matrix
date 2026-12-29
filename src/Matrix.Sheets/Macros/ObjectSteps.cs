// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>Rows (or columns) next to each other, in the order of the chart.</summary>
public readonly record struct Span(int First, int Last)
{
    internal static List<Span> Of(IReadOnlyList<int> lines)
    {
        var spans = new List<Span>();
        foreach (var i in lines)
        {
            if (spans.Count > 0 && spans[^1].Last + 1 == i)
            {
                spans[^1] = spans[^1] with { Last = i };
            }
            else
            {
                spans.Add(new Span(i, i));
            }
        }
        return spans;
    }
}

/// <summary>The cells of a chart, as <see cref="ChartSource"/> has them, but short.</summary>
public sealed record ChartCells(string On, IReadOnlyList<Span> Rows, IReadOnlyList<Span> Cols, int Top, int Left, bool InRows)
{
    /// <summary>All columns of names there are, where a treemap has use for more than one of them.</summary>
    public IReadOnlyList<Span>? Levels { get; init; }

    internal static ChartCells Of(ChartSource s) => new(s.Sheet.Name, Span.Of(s.Rows), Span.Of(s.Cols), s.Top, s.Left, s.InRows) { Levels = s.Levels.Count > 0 ? Span.Of(s.Levels) : null };

    /// <summary>The frame around all of them.</summary>
    internal Area Frame => new(Rows.Min(r => r.First), Cols.Min(c => c.First), Rows.Max(r => r.Last), Cols.Max(c => c.Last));

    internal ChartSource Now(Player p, MacroStep step)
    {
        var frame = Frame;
        // The end of the list may be somewhere else now; more columns are not drawn by themselves.
        var (sheet, now) = p.Place(step, On, frame, wider: false);
        int down = now.Row1 - frame.Row1, right = now.Col1 - frame.Col1, longer = now.Rows - frame.Rows;
        IEnumerable<int> Lines(IReadOnlyList<Span> spans, int by, int last, int more) => spans.SelectMany(s => Enumerable.Range(s.First + by, Math.Max(1, s.Last - s.First + 1 + (s.Last == last ? more : 0))));
        return new ChartSource(sheet, [.. Lines(Rows, down, frame.Row2, longer).Where(r => r <= now.Row2)], [.. Lines(Cols, right, -1, 0)], Top, Left, InRows) { Levels = [.. Lines(Levels ?? [], right, -1, 0)] };
    }

    internal bool IsSound() => On.Length is > 0 and <= 31 && (Levels is null || Levels.Count <= 100 && Levels.All(c => c.First >= 0 && c.First <= c.Last && c.Last < A1.MaxCols) && Levels.Sum(c => (long)c.Last - c.First + 1) <= 1000) && Rows.Count is > 0 and <= 10_000 && Cols.Count is > 0 and <= 10_000 && Rows.All(r => r.First >= 0 && r.First <= r.Last && r.Last < A1.MaxRows) && Cols.All(c => c.First >= 0 && c.First <= c.Last && c.Last < A1.MaxCols)
        && Rows.Sum(r => (long)r.Last - r.First + 1) <= A1.MaxRows && Cols.Sum(c => (long)c.Last - c.First + 1) <= A1.MaxCols && Top is >= 0 and <= 1000 && Left is >= 0 and <= 1000;
}

/// <summary>A new chart over the sheet.</summary>
/// <param name="Made">The name it got.</param>
public sealed record ChartStep(ChartForm Form, ChartCells Cells, string? Title, DrawingPlace Place, string Made) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override IEnumerable<(string On, Area Area)> Sources() => [(Cells.On, Cells.Frame)];

    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        var index = p.Editor.AddChart(sheet, Form, Cells.Now(p, this), Title, p.PlaceNow(this, Place, true));
        p.MadeObject(sheet, Made, Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name);
    }

    internal override bool IsSound() => base.IsSound() && Cells.IsSound() && ObjectStep.IsSound(Place) && Made.Length <= 255 && Title is not { Length: > MaxText };
}

/// <summary>Something done with what lies on a sheet: a chart, a picture, a shape.</summary>
/// <param name="Name">What it is called in the file.</param>
public abstract record ObjectStep(string Name) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override bool IsSound() => base.IsSound() && Name.Length is > 0 and <= 255;

    internal static bool IsSound(DrawingPlace p)
    {
        static bool Pair((double X, double Y) v) => v.X is >= 0 and <= 1e12 && v.Y is >= 0 and <= 1e12;
        return Pair(p.FromOffset) && Pair(p.ToOffset) && Pair(p.Corner) && Pair(p.Size);
    }
}

public sealed record ChartFormStep(string Name, ChartForm Form) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartForm(p.Sheet(this), p.Object(this), Form);
}

public sealed record ChartDataStep(string Name, ChartCells Cells) : ObjectStep(Name)
{
    internal override IEnumerable<(string On, Area Area)> Sources() => [(Cells.On, Cells.Frame)];

    internal override void Play(Player p) => p.Editor.SetChartSource(p.Sheet(this), p.Object(this), Cells.Now(p, this));

    internal override bool IsSound() => base.IsSound() && Cells.IsSound();
}

public sealed record ChartTitleStep(string Name, string Title) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartTitle(p.Sheet(this), p.Object(this), Title);

    internal override bool IsSound() => base.IsSound() && Title.Length <= MaxText;
}

/// <param name="Axis">Which one of the axes, from 0; their numbers in the file are different in every chart.</param>
public sealed record ChartAxisTitleStep(string Name, int Axis, string Title) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartAxisTitle(p.Sheet(this), p.Object(this), p.Axis(this, Axis), Title);

    internal override bool IsSound() => base.IsSound() && Axis is >= 0 and < 10 && Title.Length <= MaxText;
}

public sealed record ChartLimitsStep(string Name, int Axis, double? Min, double? Max) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartLimits(p.Sheet(this), p.Object(this), p.Axis(this, Axis), Min, Max);

    internal override bool IsSound() => base.IsSound() && Axis is >= 0 and < 10;
}

public sealed record ChartLegendStep(string Name, Side? Side) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartLegend(p.Sheet(this), p.Object(this), Side);
}

public sealed record ChartLabelsStep(string Name, bool Shown) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartLabels(p.Sheet(this), p.Object(this), Shown);
}

/// <summary>The buttons on a chart of a pivot table, with which one chooses what it shows.</summary>
public sealed record ChartButtonsStep(string Name, bool Shown) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartButtons(p.Sheet(this), p.Object(this), Shown);
}

public sealed record ChartColorStep(string Name, int Series, int? Point, Rgb? Color) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartColor(p.Sheet(this), p.Object(this), Series, Point, Color);

    internal override bool IsSound() => base.IsSound() && Series is >= 0 and <= 10_000 && Point is null or >= -3 and <= A1.MaxRows;
}

/// <summary>One series as columns, a line or an area, at the usual axis or at one of its own.</summary>
public sealed record ChartSeriesStep(string Name, int Series, ChartKind Kind, bool Second) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartSeries(p.Sheet(this), p.Object(this), Series, Kind, Second);

    internal override bool IsSound() => base.IsSound() && Series is >= 0 and <= 10_000 && Enum.IsDefined(Kind);
}

/// <summary>What the user chooses of a trend line; its colours are those of the chart.</summary>
public sealed record TrendLook(TrendKind Kind, int Order, int Period, double Forward, double Backward, double? Intercept, bool Equation, bool Fit)
{
    internal static TrendLook Of(ChartTrend t) => new(t.Kind, t.Order, t.Period, t.Forward, t.Backward, t.Intercept, t.ShowsEquation, t.ShowsFit);

    internal ChartTrend Trend => new(Kind) { Order = Order, Period = Period, Forward = Forward, Backward = Backward, Intercept = Intercept, ShowsEquation = Equation, ShowsFit = Fit };

    internal bool IsSound => Enum.IsDefined(Kind) && Order is >= 1 and <= 6 && Period is >= 2 and <= 255 && Forward is >= 0 and <= 1e6 && Backward is >= 0 and <= 1e6;
}

/// <param name="Look">Null when the line goes away.</param>
public sealed record ChartTrendStep(string Name, int Series, TrendLook? Look) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartTrend(p.Sheet(this), p.Object(this), Series, Look?.Trend);

    internal override bool IsSound() => base.IsSound() && Series is >= 0 and <= 10_000 && Look is not { IsSound: false };
}

/// <summary>What the user chooses of error bars.</summary>
/// <param name="Up">They go up from the value (or to the right).</param>
/// <param name="Down">They go down from it.</param>
/// <param name="Kind">By what they are as long as they are.</param>
/// <param name="Amount">The number, the percent, or how many deviations.</param>
/// <param name="On">The sheet with the numbers of their own.</param>
/// <param name="Plus">Those for up.</param>
/// <param name="Minus">Those for down.</param>
public sealed record ErrorLook(bool Up, bool Down, ErrorKind Kind, double Amount, string? On = null, Area? Plus = null, Area? Minus = null)
{
    /// <summary>The numbers for up stay as they are in the file, wherever they come from: typed ones, for example, or those of another sheet.</summary>
    public bool KeepsPlus { get; init; }

    /// <summary>The same for down.</summary>
    public bool KeepsMinus { get; init; }

    internal bool IsSound => (Up || Down) && Enum.IsDefined(Kind) && Amount is >= 0 and <= 1e300 && On is not { Length: 0 or > 31 };
}

/// <param name="Look">Null when they go away.</param>
public sealed record ChartErrorsStep(string Name, int Series, bool Across, ErrorLook? Look) : ObjectStep(Name)
{
    internal override IEnumerable<(string On, Area Area)> Sources() => Look is { On: { } on } l ? new[] { l.Plus, l.Minus }.OfType<Area>().Select(a => (on, a)) : [];

    internal override void Play(Player p)
    {
        var look = Look;
        if (look is { On: { } on })
        {
            // Their cells stand beside those of the values: on the sheet the recording is played on, and as far down as the list goes now.
            Area? Now(Area? a) => a is { } then ? p.Place(this, on, then, wider: false).Area : null;
            look = look with { Plus = Now(look.Plus), Minus = Now(look.Minus), On = (look.Plus ?? look.Minus) is { } any ? p.Place(this, on, any, wider: false).Sheet.Name : on };
        }
        p.Editor.SetChartErrors(p.Sheet(this), p.Object(this), Series, Across, look);
    }

    internal override bool IsSound() => base.IsSound() && Series is >= 0 and <= 10_000 && Look is not { IsSound: false };
}

/// <summary>The values as a table below the chart.</summary>
public sealed record ChartTableStep(string Name, bool Shown) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartTable(p.Sheet(this), p.Object(this), Shown);
}

/// <summary>What a box chart shows of its values.</summary>
public sealed record ChartBoxStep(string Name, bool Inclusive, bool MeanLine, bool Mean, bool Inner, bool Outliers) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartBox(p.Sheet(this), p.Object(this), new ChartBox(Inclusive, MeanLine, Mean, Inner, Outliers));
}

public sealed record ChartBinsStep(string Name, double? Width, int? Count, double? Under, double? Over) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartBins(p.Sheet(this), p.Object(this), new ChartBins(Width, Count, Under, Over));
}

public sealed record ChartTotalsStep(string Name, IReadOnlyList<int> Points) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.SetChartTotals(p.Sheet(this), p.Object(this), Points.ToHashSet());

    internal override bool IsSound() => base.IsSound() && Points.Count <= 100_000 && Points.All(i => i is >= 0 and < A1.MaxRows);
}

/// <summary>A chart laid somewhere once more, or moved to another sheet.</summary>
/// <param name="From">The sheet it is on.</param>
/// <param name="Cut">It leaves its place.</param>
/// <param name="Made">The name the new one got.</param>
public sealed record PasteChartStep(string Name, string From, bool Cut, DrawingPlace Place, string Made) : ObjectStep(Name)
{
    internal override void Play(Player p)
    {
        var (source, sheet) = (p.Object(From, Name), p.Sheet(this));
        var index = p.Editor.PasteChart(p.Editor.CopyChart(source.Sheet, source.Drawing, Cut), sheet, p.PlaceNow(this, Place, true));
        p.MadeObject(sheet, Made, Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name);
    }

    internal override bool IsSound() => base.IsSound() && From.Length is > 0 and <= 31 && Made.Length <= 255 && IsSound(Place);
}

public sealed record PlaceObjectStep(string Name, DrawingPlace Place, bool Sized) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.PlaceDrawing(p.Sheet(this), p.Object(this), p.PlaceNow(this, Place, Sized), Sized);

    internal override bool IsSound() => base.IsSound() && IsSound(Place);
}

public sealed record DescribeObjectStep(string Name, string Text) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.DescribeDrawing(p.Sheet(this), p.Object(this), Text);

    internal override bool IsSound() => base.IsSound() && Text.Length <= MaxText;
}

public sealed record DeleteObjectStep(string Name) : ObjectStep(Name)
{
    internal override void Play(Player p) => p.Editor.DeleteDrawing(p.Sheet(this), p.Object(this));
}
