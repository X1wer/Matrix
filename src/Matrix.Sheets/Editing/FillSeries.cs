// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>How cells go on when an area is filled from them.</summary>
public enum FillHow
{
    /// <summary>In their steps; a single number is repeated.</summary>
    Usual,

    /// <summary>They are repeated as they are.</summary>
    Copy,

    /// <summary>In their steps; a single number goes on by one.</summary>
    Series,

    /// <summary>Only the looks.</summary>
    Formats,

    /// <summary>Like the usual way, but the looks stay.</summary>
    Values,
    Days,
    Weekdays,
    Months,
    Years,

    /// <summary>Numbers along a straight line.</summary>
    Line,

    /// <summary>Numbers that grow by the same share: 2, 4, 8.</summary>
    Growth,
}

/// <summary>
/// How a row or column of given cells goes on. They are taken in runs of the same kind: numbers, days, words of a list ("Monday"), texts with a number
/// ("Room 7"). Each run goes on by itself, what lies between is repeated: "1, x" becomes "2, x, 3, x". All of it is measured with Excel 2024.
/// </summary>
internal sealed partial class FillSeries
{
    private readonly Workbook _book;
    private readonly FillHow _how;
    private readonly int _size;
    private readonly IReadOnlyList<string[]> _own;
    private readonly (Run? Run, int Place)[] _parts;

    /// <summary>What goes on together: by its number in the run, and how often the given cells have been gone through before it.</summary>
    /// <param name="Count">How many of the given cells belong to it.</param>
    /// <param name="At">The value that comes at a place counted from the first one of the run (negative before it).</param>
    private sealed record Run(int Count, Func<int, CellValue> At);

    /// <param name="book">The workbook.</param>
    /// <param name="how">How the cells go on.</param>
    /// <param name="given">The given cells.</param>
    /// <param name="own">The lists of words the user has made.</param>
    public FillSeries(Workbook book, FillHow how, IReadOnlyList<(Cell? Cell, int Style)> given, IReadOnlyList<string[]>? own = null)
    {
        (_book, _how, _size, _own) = (book, how, given.Count, own ?? []);
        _parts = new (Run?, int)[given.Count];
        var kinds = given.Select(g => KindOf(g.Cell, g.Style)).ToArray();
        for (var i = 0; i < given.Count;)
        {
            if (kinds[i] is not { } kind)
            {
                i++;
                continue;
            }
            // Empty cells do not part what belongs together.
            var places = new List<int> { i };
            var j = i + 1;
            for (; j < given.Count; j++)
            {
                if (kinds[j] is { } next && next.With(kind) is { } both)
                {
                    kind = both;
                    places.Add(j);
                }
                else if (!IsEmpty(given[j].Cell))
                {
                    break;
                }
            }
            var run = Make(kind, [.. places.Select(p => given[p].Cell!.Constant)], alone: given.Count == 1);
            if (run is not null && kind.Name == Numbers && _how != FillHow.Growth && places.Count > 2 && places.Count < given.Count && places[^1] - places[0] >= places.Count && given.Where((_, p) => !places.Contains(p)).All(g => IsEmpty(g.Cell)) && !IsEven([.. places.Select(p => given[p].Cell!.Constant.Number)]))
            {
                // A line through numbers with gaps between them is drawn through the gaps as well.
                All(places, given);
                return;
            }
            for (var p = 0; p < places.Count; p++)
            {
                _parts[places[p]] = (run, p);
            }
            i = j;
        }
    }

    /// <summary>The value at a place counted from the first given cell; null when that cell is copied.</summary>
    public CellValue? At(int index)
    {
        WorkGuard.Tick();
        if (_line is not null)
        {
            return _line(index);
        }
        var place = (index % _size + _size) % _size;
        var (run, at) = _parts[place];
        return run?.At((index - place) / _size * run.Count + at);
    }

    // ---- Lines through gaps ----

    private Func<int, CellValue?>? _line;

    private void All(List<int> places, IReadOnlyList<(Cell? Cell, int Style)> given)
    {
        var (start, slope) = Line([.. places.Select(p => (double)p)], [.. places.Select(p => given[p].Cell!.Constant.Number)]);
        _line = i => Tidy(start + i * slope);
    }

    // ---- Kinds ----

    private const string Numbers = "number", Dates = "day", Hours = "time", Words = "word", AtStart = "text >", AtEnd = "text <";

    /// <param name="Name">What tells it apart from others, such as what stands before and after the number of a text.</param>
    /// <param name="Lists">The lists a word is in: "May" can be a long and a short name.</param>
    private sealed record Kind(string Name, IReadOnlyList<string[]> Lists)
    {
        /// <summary>What is the same about two cells; null when they do not belong together.</summary>
        public Kind? With(Kind other) => Name != other.Name ? null : Name != Words ? this : Lists.Where(other.Lists.Contains).ToList() is { Count: > 0 } both ? new Kind(Name, both) : null;
    }

    private static bool IsEmpty(Cell? cell) => cell is null or { Formula: null, Constant.IsEmpty: true };

    private Kind? KindOf(Cell? cell, int style)
    {
        if (cell is null || cell.Formula is not null)
        {
            return null;
        }
        var v = cell.Constant;
        if (v.IsNumber)
        {
            return !NumberFormat.For(_book.Styles[style].Format).IsDate ? new Kind(Numbers, []) : new Kind(v.Number < 1 ? Hours : Dates, []);
        }
        if (!v.IsText)
        {
            return null;
        }
        // Lists of one's own come first: whoever has made one means it.
        IReadOnlyList<string[]> lists = [.. _own.Where(l => PlaceOf(l, v.Text) >= 0), .. Lists.GetValueOrDefault(v.Text) ?? []];
        if (lists.Count > 0)
        {
            return new Kind(Words, lists);
        }
        // A text that begins with a number and a space: "7 apples", "1. week"; or ends with one: "Room 7", "Room 8".
        foreach (var (name, pattern) in new[] { (AtStart, NumberFirst()), (AtEnd, NumberLast()) })
        {
            if (pattern.Match(v.Text) is { Success: true } m)
            {
                return new Kind(name + m.Groups["before"].Value + "\n" + m.Groups["after"].Value, []);
            }
        }
        return null;
    }

    private static int PlaceOf(string[] list, string word) => Array.FindIndex(list, x => x.Equals(word, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\A(?<before>|.*?[^0-9])(?<number>[0-9]{1,15})(?<after>\.?)\s*\z", RegexOptions.Singleline)]
    private static partial Regex NumberLast();

    [GeneratedRegex(@"\A(?<before>)(?<number>[0-9]{1,15})(?<after>\.?[ ].*)\z", RegexOptions.Singleline)]
    private static partial Regex NumberFirst();

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string[]>>> KnownLists = [];

    /// <summary>The names of months, days and quarters in the language of the workbook, and in English: in which lists a word stands.</summary>
    private IReadOnlyDictionary<string, IReadOnlyList<string[]>> Lists => KnownLists.GetOrAdd(_book.Culture.Name + " " + CultureInfo.CurrentCulture.Name, _ =>
    {
        var all = new Dictionary<string, IReadOnlyList<string[]>>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var list in ListsOf(_book.Culture))
        {
            foreach (var word in list.Distinct())
            {
                all[word] = [.. all.GetValueOrDefault(word) ?? [], list];
            }
        }
        return all;
    });

    private static IEnumerable<string[]> ListsOf(CultureInfo culture)
    {
        foreach (var c in culture.TwoLetterISOLanguageName == "en" ? [culture] : new[] { culture, CultureInfo.GetCultureInfo("en-US") })
        {
            yield return c.DateTimeFormat.MonthNames[..12];
            // Excel leaves the dots of short names out; Windows has them in some languages.
            if (c.DateTimeFormat.AbbreviatedMonthNames[..12] is var months && months.Any(m => m.EndsWith('.')))
            {
                yield return [.. months.Select(m => m.TrimEnd('.'))];
            }
            yield return months;
            yield return c.DateTimeFormat.DayNames;
            yield return c.DateTimeFormat.AbbreviatedDayNames;
        }
        // The quarters begin anew after the fourth.
        static string[] Four(string text) => [.. Enumerable.Range(1, 4).Select(q => string.Format(CultureInfo.InvariantCulture, text, q))];
        foreach (var text in culture.TwoLetterISOLanguageName == "hu" ? new[] { "N{0}", "N {0}", "{0}. n.", "{0}. negyedév", "{0} negyedév", "Negyedév {0}" } : culture.TwoLetterISOLanguageName == "en" ? ["Q{0}", "Q {0}", "Qtr {0}", "Qtr{0}", "Quarter {0}", "Quarter{0}"] : [])
        {
            yield return Four(text);
        }
    }

    // ---- How they go on ----

    private Run? Make(Kind kind, CellValue[] values, bool alone)
    {
        var n = values.Length;
        switch (kind.Name)
        {
            case Numbers:
                return MakeNumbers([.. values.Select(v => v.Number)], alone);
            case Hours:
                if (_how is FillHow.Days or FillHow.Weekdays or FillHow.Months or FillHow.Years)
                {
                    return null;
                }
                return n == 1 ? new Run(1, i => Tidy(values[0].Number + i / 24.0)) : MakeNumbers([.. values.Select(v => v.Number)], false);
            case Dates:
                return MakeDays([.. values.Select(v => v.Number)]);
            case Words:
                return MakeWords(kind.Lists[0], [.. values.Select(v => v.Text)]);
        }
        if (_how is not (FillHow.Usual or FillHow.Series or FillHow.Values))
        {
            return null;
        }
        var first = kind.Name.StartsWith(AtStart, StringComparison.Ordinal);
        var parts = values.Select(v => (first ? NumberFirst() : NumberLast()).Match(v.Text)).ToArray();
        var numbers = parts.Select(p => long.Parse(p.Groups["number"].Value, CultureInfo.InvariantCulture)).ToArray();
        var step = n == 1 ? 1 : numbers[1] - numbers[0];
        if (!Enumerable.Range(1, n - 1).All(i => numbers[i] - numbers[i - 1] == step))
        {
            return null;
        }
        var (before, after) = (parts[0].Groups["before"].Value, parts[0].Groups["after"].Value);
        // "Room 07" is followed by "Room 08"; a number the text begins with loses its zeros.
        var width = !first && parts[0].Groups["number"].Value is ['0', ..] and var zeros ? zeros.Length : 1;
        return new Run(n, i => before + Math.Abs(numbers[0] + i * step).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0') + after);
    }

    private Run? MakeNumbers(double[] x, bool alone)
    {
        var n = x.Length;
        switch (_how)
        {
            case FillHow.Days or FillHow.Weekdays or FillHow.Months or FillHow.Years:
                return null;
            case FillHow.Growth:
                if (n == 1 || x.Any(v => v <= 0))
                {
                    // No share can be told from these; Excel gives zeros after several of them.
                    return n == 1 ? null : new Run(n, _ => 0.0);
                }
                var (from, by) = Line([.. Enumerable.Range(0, n).Select(i => (double)i)], [.. x.Select(v => Math.Log(v))]);
                var same = Enumerable.Range(1, n - 1).All(i => Math.Abs(x[i] / x[i - 1] - x[1] / x[0]) <= 1e-12 * Math.Abs(x[1] / x[0]));
                return new Run(n, i => same ? Tidy(x[0] * Math.Pow(x[1] / x[0], i)) : Tidy(Math.Exp(from + i * by)));
        }
        if (n == 1)
        {
            // One number alone repeats; among other cells it goes on.
            return alone && _how is FillHow.Usual or FillHow.Values ? null : new Run(1, i => Tidy(x[0] + i));
        }
        if (IsEven(x))
        {
            return new Run(n, i => Tidy(x[0] + i * (x[1] - x[0])));
        }
        var (start, slope) = Line([.. Enumerable.Range(0, n).Select(i => (double)i)], x);
        return new Run(n, i => Tidy(start + i * slope));
    }

    private static bool IsEven(double[] x) => Enumerable.Range(1, x.Length - 1).All(i => Math.Abs(x[i] - x[i - 1] - (x[1] - x[0])) <= 1e-9 * Math.Max(1, Math.Abs(x[i])));

    /// <summary>The straight line through some points.</summary>
    private static (double Start, double Slope) Line(double[] places, double[] values)
    {
        double middle = places.Average(), average = values.Average();
        var slope = places.Zip(values, (p, v) => (p - middle) * (v - average)).Sum() / places.Sum(p => (p - middle) * (p - middle));
        return (average - slope * middle, slope);
    }

    /// <summary>To the digits Excel has: 0.1, 0.2 is followed by 0.3 and not by 0.30000000000000004.</summary>
    private static double Tidy(double x) => double.Parse(x.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private Run? MakeWords(string[] list, string[] words)
    {
        var n = words.Length;
        var isOwn = _own.Contains(list);
        var days = list.Length == 7 && !isOwn;
        if (_how is FillHow.Line or FillHow.Growth or FillHow.Years || _how is FillHow.Days or FillHow.Weekdays && !days || _how == FillHow.Months && (list.Length != 12 || isOwn))
        {
            return null;
        }
        var places = words.Select(t => PlaceOf(list, t)).ToArray();
        var step = n == 1 ? 1 : Round(places[1] - places[0], list.Length);
        if (n > 1 && (step == 0 || !Enumerable.Range(1, n - 1).All(i => Round(places[i] - places[i - 1], list.Length) == step)))
        {
            return null;
        }
        if (_how != FillHow.Weekdays)
        {
            // Written as in the list, the words of the list come as they are; otherwise their letters follow the given word.
            var exact = words[0] == list[places[0]];
            return new Run(n, i => list[Round(places[0] + i * step, list.Length)] is var word && exact ? word : Like(words[0], word));
        }
        // Saturday and Sunday are left out, and count as Friday when it begins with them. The list begins with Sunday, a week with Monday.
        int Of(int place) => Round(place - 1, 7);
        var (first, by) = (Math.Min(4, Of(places[0])), n == 1 ? 1 : Of(places[1]) - Of(places[0]));
        return by % 5 == 0 ? null : new Run(n, i => Like(words[0], list[Round(first + i * by, 5) + 1]));
    }

    private static int Round(int x, int length) => (x % length + length) % length;

    /// <summary>As large or small letters as the given word has.</summary>
    private static string Like(string sample, string word) => sample.Length > 1 && sample.Any(char.IsLetter) && sample.All(c => !char.IsLetter(c) || char.IsUpper(c)) ? word.ToUpper(CultureInfo.CurrentCulture)
        : sample.Length == 0 || word.Length == 0 ? word : (char.IsUpper(sample[0]) ? char.ToUpper(word[0], CultureInfo.CurrentCulture) : char.IsLower(sample[0]) ? char.ToLower(word[0], CultureInfo.CurrentCulture) : word[0]) + word[1..];

    // ---- Days ----

    private Run? MakeDays(double[] x)
    {
        var n = x.Length;
        var offset = _book.Date1904 ? Serial.Offset1904 : 0;
        // Everything below counts from 1900.
        var days = x.Select(v => v + offset).ToArray();
        CellValue Back(double? serial) => serial is { } s and >= 1 and < Serial.Max + 1 ? s - offset : ErrorCode.Num;
        if (_how is FillHow.Line or FillHow.Growth)
        {
            return null;
        }
        if (_how is FillHow.Usual or FillHow.Series or FillHow.Values)
        {
            if (n == 1)
            {
                return new Run(1, i => Back(days[0] + i));
            }
            if (MonthStep(days) is { } months)
            {
                return new Run(n, i => Back(AddMonths(days[0], i * months.Step, months.Last)));
            }
            return IsEven(days) ? new Run(n, i => Back(Tidy(days[0] + i * (days[1] - days[0])))) : null;
        }
        // From here on the time of the day does not count.
        days = [.. days.Select(Math.Floor)];
        var step = n == 1 ? 0 : days[1] - days[0];
        var even = IsEven(days);
        var monthly = n == 1 ? null : MonthStep(days);
        if (n > 1 && !even && monthly is null)
        {
            return null;
        }
        switch (_how)
        {
            case FillHow.Days:
                return n == 1 ? new Run(1, i => Back(days[0] + i)) : even ? new Run(n, i => Back(days[0] + i * step)) : new Run(n, i => Back(AddMonths(days[0], i * monthly!.Value.Step, monthly.Value.Last)));
            case FillHow.Months:
                if (n == 1)
                {
                    return new Run(1, i => Back(AddMonths(days[0], i, IsLast(days[0]))));
                }
                return monthly is { } m ? new Run(n, i => Back(AddMonths(days[0], i * m.Step, m.Last))) : new Run(n, i => Back(Shifted(i, 1)));
            case FillHow.Years:
                if (n == 1)
                {
                    return new Run(1, i => Back(AddMonths(days[0], 12 * i, false)));
                }
                // Days a whole number of years apart go on like this; others all move on by a year.
                return monthly is { Step: var s, Last: var last } ? s % 12 == 0 ? new Run(n, i => Back(AddMonths(days[0], i * s, false)))
                    : new Run(n, i => Back(AddMonths(days[0], 12 * Rounds(i, n) + Round(i, n) * s, last))) : new Run(n, i => Back(Shifted(i, 12)));
        }
        // Working days.
        if (n == 1 || step is 1 or -1)
        {
            var way = n == 1 ? 1 : (int)step;
            return new Run(n, i => Back(Working(days[0], i * way)));
        }
        if (monthly is { } w)
        {
            return new Run(n, i => Back(ToFriday(AddMonths(days[0], i * w.Step, w.Last))));
        }
        // The same days of the next weeks; when they lie further apart than a week, of the next months.
        return step == 0 ? new Run(n, _ => Back(days[0])) : Math.Abs(step) <= 7 ? new Run(n, i => Back(ToFriday(days[0] + 7 * Rounds(i, n) + Round(i, n) * step))) : new Run(n, i => Back(ToFriday(Shifted(i, 1))));

        // The first day moved on by months, and the others as many days behind it as they were.
        double? Shifted(int i, int by) => AddMonths(days[0], by * Rounds(i, n), IsLast(days[0]) && by == 1) is { } day ? day + Round(i, n) * step : null;
    }

    /// <summary>How often all given cells have been gone through before a place.</summary>
    private static int Rounds(int index, int count) => (index - Round(index, count)) / count;

    private static bool IsLast(double serial) => Serial.Date(serial) is var (y, m, d) && y >= 1900 && d == DateTime.DaysInMonth(y, m);

    /// <summary>So many working days after a day (before it, when negative); a day of the weekend counts as the one before.</summary>
    internal static double Working(double day, int count)
    {
        var way = Math.Sign(count);
        // 0 is Monday.
        int Of(double d) => (Serial.DayOfWeek(d) + 6) % 7;
        var weeks = Math.Max(0, Math.Abs(count) / 5 - 1);
        for (var left = Math.Abs(count) - weeks * 5; left > 0; left -= Of(day) < 5 ? 1 : 0)
        {
            day += way;
        }
        return day + way * weeks * 7;
    }

    /// <summary>The Friday before, when a day falls on a weekend.</summary>
    private static double? ToFriday(double? day) => day is { } d ? Serial.DayOfWeek(d) switch { 6 => d - 1, 0 => d - 2, _ => d } : null;

    /// <summary>Dates on the same day of different months ("1 January, 1 February") go on by months.</summary>
    private static (int Step, bool Last)? MonthStep(double[] values)
    {
        if (values.Any(v => v != Math.Floor(v) || v is < 1 or > Serial.Max))
        {
            return null;
        }
        var dates = values.Select(Serial.Date).ToArray();
        var last = values.All(IsLast);
        if (!last && dates.Any(d => d.Day != dates[0].Day))
        {
            return null;
        }
        var months = dates.Select(d => d.Year * 12 + d.Month).ToArray();
        var step = months[1] - months[0];
        return step != 0 && Enumerable.Range(1, months.Length - 1).All(i => months[i] - months[i - 1] == step) ? (step, last) : null;
    }

    private static double? AddMonths(double serial, int months, bool last)
    {
        var (y, m, d) = Serial.Date(serial);
        var total = (long)y * 12 + m - 1 + months;
        var (ny, nm) = ((int)(total / 12), (int)(total % 12) + 1);
        return ny is < 1900 or > 9999 ? null : Serial.From(ny, nm, last ? DateTime.DaysInMonth(ny, nm) : Math.Min(d, DateTime.DaysInMonth(ny, nm)));
    }
}
