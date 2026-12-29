// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>A list that is to be looked ahead.</summary>
/// <param name="Sheet">Its sheet.</param>
/// <param name="Values">The values, one below the other.</param>
/// <param name="Times">The column with their times; null: they just follow each other.</param>
/// <param name="Ahead">So many steps.</param>
/// <param name="Season">After so many steps the same comes again; 0: nothing does.</param>
/// <param name="Certainty">How sure the range is to be, 0.95 for 95%.</param>
/// <param name="Sum">Values of the same time are added up; else their mean counts.</param>
public sealed record ForecastPlan(Sheet Sheet, Area Values, int? Times, int Ahead, int Season, double Certainty, bool Sum)
{
    public const int MostAhead = 500, MostRows = 20_000;

    /// <summary>A gap counts as nothing; else as something between its neighbours.</summary>
    public bool GapsAreZero { get; init; }

    internal bool IsSound() => Values.Cols == 1 && Values is { Row1: >= 0, Row2: < A1.MaxRows, Col1: >= 0 and < A1.MaxCols } && Values.Row2 >= Values.Row1 && Times is null or (>= 0 and < A1.MaxCols) && Ahead is >= 1 and <= MostAhead && Season is >= 0 and <= Smoothing.LongestSeason and not 1 && Certainty is >= .5 and <= .999;
}

/// <summary>A list somebody may want to look ahead: which columns could be its times, and which its values.</summary>
public sealed record ForecastList(Sheet Sheet, Area Data, IReadOnlyList<int> Times, IReadOnlyList<int> Values, IReadOnlyDictionary<int, string> Names);

/// <summary>What looking ahead gives, and what has to be said about it.</summary>
/// <param name="Known">The values there are, by their times.</param>
/// <param name="Next">What is expected: the time, the value, and how low and how high it may be.</param>
/// <param name="Suggested">The length of the season that is seen in the list; 0 for none.</param>
/// <param name="LeftOut">So many rows had no number or no time.</param>
/// <param name="Gaps">So many times were missing in between.</param>
/// <param name="Repeats">So many rows had the same time as another one.</param>
/// <param name="IsStraight">The values went up and down so much that only a straight line can be drawn on.</param>
/// <param name="AreDays">The times are days.</param>
/// <param name="Season">The length of what comes again, as far as it could be taken into account; 1 for nothing.</param>
public sealed record ForecastView(IReadOnlyList<(double Time, double Value)> Known, IReadOnlyList<(double Time, double Value, double Low, double High)> Next, int Suggested, int LeftOut, int Gaps, int Repeats, bool IsStraight, bool AreDays, int Season)
{
    /// <summary>Fewer than ten values say little.</summary>
    public bool IsShort => Count < 10;

    /// <summary>So many values there are.</summary>
    public int Count => Known.Count(k => !double.IsNaN(k.Value));

    /// <summary>So many values there have to be at least.</summary>
    public const int Least = 3;
}

/// <summary>Looking ahead: how a list would go on.</summary>
public sealed partial class Editor
{
    /// <summary>The list around a cell, if one could look ahead with it. Throws when there is none.</summary>
    public ForecastList ForecastListAt(Sheet sheet, Area selection)
    {
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        var area = (selection.IsSingle || selection.IsWholeCols || selection.IsWholeRows ? ListRegion(sheet, selection) : selection).Intersect(sheet.UsedArea) ?? throw new EditRefusedException("refused.forecastNoList");
        // Words at the top are headings.
        var top = area.Row1;
        while (top < area.Row2 && !Enumerable.Range(area.Col1, area.Cols).Any(c => sheet.ValueAt(top, c).IsNumber))
        {
            top++;
        }
        var data = area with { Row1 = top };
        List<int> times = [], values = [];
        var names = new Dictionary<int, string>();
        for (var c = area.Col1; c <= Math.Min(area.Col2, area.Col1 + 200); c++)
        {
            var column = Book.Calculator.ValuesIn(sheet, data with { Col1 = c, Col2 = c }).Where(v => v.Value.IsNumber).Take(5000).ToList();
            if (column.Count < ForecastView.Least)
            {
                continue;
            }
            var areDays = column.Count(v => NumberFormat.For(Book.Styles[sheet.StyleAt(v.Row, c)].Format).IsDate) > column.Count / 2;
            var goesUp = column.Zip(column.Skip(1)).All(p => p.Second.Value.Number > p.First.Value.Number);
            var isEven = goesUp && column.Zip(column.Skip(1)).Select(p => Math.Round(p.Second.Value.Number - p.First.Value.Number, 9)).Distinct().Count() == 1;
            if (areDays || isEven && values.Count == 0 && column.TrueForAll(v => v.Value.Number == Math.Floor(v.Value.Number)))
            {
                times.Add(c);
            }
            if (!areDays)
            {
                values.Add(c);
            }
            names[c] = Enumerable.Range(area.Row1, top - area.Row1).Select(r => sheet.ValueAt(r, c)).LastOrDefault(v => v.IsText && v.Text.Trim().Length > 0) is { IsText: true } head ? head.Text.Trim() : "";
        }
        // Years or running numbers that are all there is are what is looked at.
        times.RemoveAll(c => values.Count == 1 && values[0] == c);
        if (values.Count == 0)
        {
            throw new EditRefusedException("refused.forecastNoList");
        }
        return new ForecastList(sheet, data, times, values, names);
    }

    private Smoothing Smooth(ForecastPlan plan, out int leftOut, out bool areDays, bool forSeason = false)
    {
        if (!plan.IsSound())
        {
            throw new EditRefusedException("refused.tooMany");
        }
        var (sheet, a) = (plan.Sheet, plan.Values);
        var last = Math.Min(a.Row2, sheet.UsedArea.Row2);
        if (last - a.Row1 + 1 > ForecastPlan.MostRows)
        {
            throw new EditRefusedException("refused.forecastLong", ForecastPlan.MostRows);
        }
        List<double> y = [], t = [];
        (leftOut, areDays) = (0, false);
        var days = 0;
        for (var r = a.Row1; r <= last; r++)
        {
            WorkGuard.Tick();
            var v = sheet.ValueAt(r, a.Col1);
            if (plan.Times is not { } times)
            {
                y.Add(v.IsNumber ? v.Number : double.NaN);
                t.Add(t.Count + 1);
                leftOut += v.IsNumber ? 0 : 1;
                continue;
            }
            var at = sheet.ValueAt(r, times);
            if (!at.IsNumber || !v.IsNumber && !v.IsEmpty)
            {
                leftOut += at.IsEmpty && v.IsEmpty ? 0 : 1;
                continue;
            }
            y.Add(v.IsNumber ? v.Number : double.NaN);
            t.Add(at.Number);
            days += NumberFormat.For(Book.Styles[sheet.StyleAt(r, times)].Format).IsDate ? 1 : 0;
        }
        areDays = days > t.Count / 2;
        if (y.Count(v => !double.IsNaN(v)) < ForecastView.Least || t.Distinct().Count() < ForecastView.Least)
        {
            throw new EditRefusedException("refused.forecastFew", ForecastView.Least);
        }
        return Smoothing.Of([.. y], [.. t], forSeason ? 1 : plan.Season, plan.GapsAreZero ? 0 : 1, plan.Sum ? 7 : 1, Book.Date1904, out _) ?? throw new EditRefusedException("refused.forecastTimes");
    }

    /// <summary>The length of the season to be proposed for a list; 0 when none is seen.</summary>
    public int SuggestSeason(ForecastPlan plan) => Smooth(plan with { Season = 0 }, out _, out var areDays, forSeason: true).SuggestSeason(areDays);

    /// <summary>How the list would go on. Nothing is changed.</summary>
    public ForecastView LookAhead(ForecastPlan plan)
    {
        var s = Smooth(plan, out var leftOut, out var areDays);
        var next = new List<(double Time, double Value, double Low, double High)>();
        var before = double.NegativeInfinity;
        for (var i = 1; i <= plan.Ahead; i++)
        {
            var time = s.Times.Later(i);
            CellValue value = s.At(time), range = s.Range(time, plan.Certainty);
            // Numbers too large for their squares, or the end of the calendar: what comes out then looks like an answer and is none.
            if (!(time > before) || areDays && time >= Serial.Max + 1 || !value.IsNumber || !range.IsNumber || !double.IsFinite(value.Number) || !double.IsFinite(value.Number + range.Number) || !double.IsFinite(value.Number - range.Number))
            {
                throw new EditRefusedException("refused.forecastNumbers");
            }
            next.Add((time, value.Number, value.Number - range.Number, value.Number + range.Number));
            before = time;
        }
        return new ForecastView(s.Times.Known, next, SuggestSeason(plan), leftOut, s.Times.Gaps, s.Times.Repeats, s.IsStraight, areDays, s.Season);
    }

    /// <summary>The number format for what is expected: that of the list, and where it has none one without a dozen digits.</summary>
    public string ForecastFormat(ForecastPlan plan)
    {
        var own = Book.Styles[plan.Sheet.StyleAt(plan.Values.Row1, plan.Values.Col1)].Format;
        if (!NumberFormat.For(own).IsGeneral)
        {
            return own;
        }
        var numbers = Book.Calculator.ValuesIn(plan.Sheet, plan.Values).Where(v => v.Value.IsNumber).Select(v => v.Value.Number).Take(ForecastPlan.MostRows).ToList();
        return numbers.TrueForAll(n => n == Math.Floor(n)) && numbers.Exists(n => Math.Abs(n) >= 100) ? "#,##0" : "#,##0.00";
    }

    /// <summary>The columns of numbers on a sheet made by <see cref="MakeForecast"/>, without the sentences above them.</summary>
    public static Area NumbersOfForecast(Sheet made)
    {
        var used = made.UsedArea;
        var top = used.Row1;
        while (top < used.Row2 && made.ValueAt(top, 4).IsEmpty)
        {
            top++;
        }
        return new Area(top, 0, used.Row2, 4);
    }

    /// <summary>
    /// Puts the list and how it would go on onto a new sheet, with a chart. What is expected stands there as formulas (FORECAST.ETS), so that Excel says the same, and what the numbers mean is written above them.
    /// </summary>
    public Sheet MakeForecast(ForecastPlan plan, string name)
    {
        var sheet = new Sheet(Book, FreeName(name)) { SheetId = NextSheetId, Changed = true };
        using var note = Note(plan.Sheet, [], () => new ForecastStep(plan.Values, plan.Times, plan.Ahead, plan.Season, plan.Certainty, plan.Sum, name, sheet.Name) { GapsAreZero = plan.GapsAreZero ? true : null });
        CheckStructure();
        var view = LookAhead(plan);
        string HeadOf(int col)
        {
            for (var r = plan.Values.Row1 - 1; r >= Math.Max(0, plan.Values.Row1 - 3); r--)
            {
                if (plan.Sheet.ValueAt(r, col) is { IsText: true } v && v.Text.Trim() is { Length: > 0 } text)
                {
                    return text.Length > 60 ? text[..60] : text;
                }
            }
            return "";
        }
        var what = HeadOf(plan.Values.Col1);
        var percent = (plan.Certainty * 100).ToString("0.#", Book.Culture);
        var lines = new List<string>
        {
            Hungarian ? "Ez becslés, nem biztos jövő: azt mutatja, hogyan folytatódna a sor, ha minden úgy menne tovább, mint eddig." : "This is an estimate, not a certain future: it shows how the list would go on if everything went on as before.",
            Hungarian ? $"100 esetből körülbelül {percent} alkalommal várható, hogy a valódi szám a „Legalább” és a „Legfeljebb” közé esik. Minél messzebb nézünk előre, annál bizonytalanabb." : $"In about {percent} of 100 cases the real number is expected between \"At least\" and \"At most\". The further we look ahead, the less certain it is.",
            view.Season > 1 ? Hungarian ? $"Figyelembe vett ismétlődés: {plan.Season} lépésenként." : $"What comes again is taken into account: every {plan.Season} steps." : plan.Season > 1 ? Hungarian ? $"Az ismétlődést ({plan.Season} lépés) nem vettük figyelembe, mert kevés hozzá az adat." : $"What comes again ({plan.Season} steps) is not taken into account, because there are too few values for it." : Hungarian ? "Ismétlődést nem vettünk figyelembe." : "Nothing that comes again is taken into account.",
        };
        if (view.IsShort)
        {
            lines.Add(Hungarian ? $"Vigyázat: csak {view.Count} adatból készült, ezért nagyon bizonytalan." : $"Careful: it is made of only {view.Count} values, so it is very uncertain.");
        }
        if (view.Gaps > 0)
        {
            lines.Add(Hungarian ? $"Vigyázat: {view.Gaps} időpont hiányzott a sorból; {(plan.GapsAreZero ? "ezek nullának számítanak" : "ezek helyére a szomszédaik közötti szám került")}." : $"Careful: {view.Gaps} times were missing; {(plan.GapsAreZero ? "they count as zero" : "a number between their neighbours was taken for them")}.");
        }
        if (view.IsStraight)
        {
            lines.Add(Hungarian ? "Vigyázat: a lista erősen ingadozik, ezért csak egy egyenes vonallal folytatható." : "Careful: the list goes up and down a lot, so it can only be continued with a straight line.");
        }
        if (view.LeftOut > 0)
        {
            lines.Add(Hungarian ? $"Kimaradt {view.LeftOut} sor, mert nincs benne szám vagy időpont." : $"{view.LeftOut} rows are left out, because they have no number or no time.");
        }
        if (view.Repeats > 0)
        {
            lines.Add(Hungarian ? $"{view.Repeats} sornak ugyanaz az időpontja, mint egy másiknak: {(plan.Sum ? "az összegük" : "az átlaguk")} számít." : $"{view.Repeats} rows have the same time as another one: {(plan.Sum ? "their sum" : "their average")} counts.");
        }
        lines.Add(Hungarian ? "Ha a listába új adat kerül, ez a lap nem követi: olyankor készítsd el újra." : "When new values get into the list, this sheet does not follow: make it again then.");
        const int Grey = 0xE8EEF4;
        int bold = Book.Styles.With(0, new StyleChange { Bold = true, FontSize = 14 }), head = Book.Styles.With(0, new StyleChange { Bold = true, Fill = Grey, HAlign = HAlign.Center, Wrap = true });
        var timeStyle = plan.Times is { } times ? StyleFor(plan.Sheet, new CellPos(plan.Values.Row1, times)) : 0;
        var numberStyle = Book.Styles.With(0, new StyleChange { Format = ForecastFormat(plan) });
        var guess = Book.Styles.With(numberStyle, new StyleChange { Italic = true });
        int top = lines.Count + 2, first = top + 1, known = view.Known.Count, end = first + known + plan.Ahead - 1;
        Do("undo.forecast", sheet, new Area(top, 0, end, 4), () =>
        {
            Book.InsertSheet(Book.Sheets.IndexOf(plan.Sheet) + 1, sheet);
            void Put(int row, int col, CellValue v, int style) => Book.Put(sheet, row, col, new Cell(v, null, style));
            void PutFormula(int row, int col, string text, int style) => Book.Put(sheet, row, col, new Cell(CellValue.Empty, new Formula(Parser.Parse(text, FormulaSyntax.InFile, row, col), null), style));
            Put(0, 0, (Hungarian ? "Előrejelzés" : "Forecast") + (what.Length > 0 ? ": " + what : ""), bold);
            for (var i = 0; i < lines.Count; i++)
            {
                Put(i + 1, 0, lines[i], 0);
            }
            string[] heads = Hungarian ? ["Idő", "Tény", "Becslés", "Legalább", "Legfeljebb"] : ["Time", "Known", "Estimate", "At least", "At most"];
            if (plan.Times is { } from && HeadOf(from) is { Length: > 0 } own)
            {
                heads[0] = own;
            }
            else if (plan.Times is null)
            {
                heads[0] = Hungarian ? "Sorszám" : "Number";
            }
            for (var c = 0; c < heads.Length; c++)
            {
                Put(top, c, heads[c], head);
            }
            for (var i = 0; i < known; i++)
            {
                WorkGuard.Tick();
                Put(first + i, 0, view.Known[i].Time, timeStyle);
                Put(first + i, 1, double.IsNaN(view.Known[i].Value) ? CellValue.Empty : view.Known[i].Value, numberStyle);
            }
            string values = $"$B${first + 1}:$B${first + known}", at = $"$A${first + 1}:$A${first + known}", how = $"{plan.Season.ToString(CultureInfo.InvariantCulture)},{(plan.GapsAreZero ? 0 : 1)},1", sure = plan.Certainty.ToString("R", CultureInfo.InvariantCulture);
            // The lines of the chart begin where the known one ends.
            var last = view.Known.ToList().FindLastIndex(k => !double.IsNaN(k.Value));
            for (var c = 2; c <= 4; c++)
            {
                PutFormula(first + last, c, $"$B{first + last + 1}", guess);
            }
            for (var i = 0; i < plan.Ahead; i++)
            {
                WorkGuard.Tick();
                var r = first + known + i;
                Put(r, 0, view.Next[i].Time, timeStyle);
                PutFormula(r, 2, $"_xlfn.FORECAST.ETS(A{r + 1},{values},{at},{how})", guess);
                PutFormula(r, 3, $"C{r + 1}-_xlfn.FORECAST.ETS.CONFINT(A{r + 1},{values},{at},{sure},{how})", guess);
                PutFormula(r, 4, $"C{r + 1}+_xlfn.FORECAST.ETS.CONFINT(A{r + 1},{values},{at},{sure},{how})", guess);
            }
            Book.PutColumns(sheet, 0, 0, x => x with { Width = 14 });
            Book.PutColumns(sheet, 1, 4, x => x with { Width = 15 });
            var source = new ChartSource(sheet, [.. Enumerable.Range(top, end - top + 1)], [0, 1, 2, 3, 4], 1, 1, false);
            // Beside the numbers, ten columns wide and twenty-two rows high; one unit is a pixel's 9525th part.
            const double Column = 64 * 9525, Row = 20 * 9525;
            var chart = AddChart(sheet, new ChartForm(ChartKind.Line), source, (what.Length > 0 ? what + " – " : "") + (Hungarian ? "előrejelzés" : "forecast"), new DrawingPlace(new CellPos(top, 6), (0, 0), new CellPos(top + 22, 16), (0, 0), (Column * 7.6, top * Row), (10 * Column, 22 * Row)));
            // One colour for all that is expected: a strong line for the estimate, thin ones for its bounds.
            var orange = new Rgb(0xC55A11);
            ChangeChart("undo.forecast", sheet, Drawing.Of(sheet).First(d => d.Index == chart), e =>
            {
                e.SetColor(1, null, orange);
                ((ChartEdit)e).SetBound(2, orange);
                ((ChartEdit)e).SetBound(3, orange);
            }, n => new ChartColorStep(n, 1, null, orange));
        });
        return sheet;
    }
}
