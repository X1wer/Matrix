// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>A series or a point of a chart that shows a pivot table: a column or a row of the table that is no total.</summary>
/// <param name="At">Which one it is among the columns behind the names, or the rows below the headings.</param>
/// <param name="Name">What a series is called.</param>
/// <param name="Items">The items on the way to it: each field with the place of its item, <see cref="PivotLine.Skipped"/> for one that is folded away.</param>
/// <param name="Value">Which of the values, where their names are among the fields.</param>
internal sealed record PivotEnd(int At, string Name, IReadOnlyList<(int Field, int Place)> Items, int? Value)
{
    /// <summary>What the value of a series is called, also where it is the only one.</summary>
    public string? Of { get; init; }

    /// <summary>By this it is found again after the table has been worked out anew.</summary>
    public string Key { get; init; } = "";

    /// <summary>The same without the value: a sum that has become an average is still about the same thing.</summary>
    public string Loose { get; init; } = "";
}

/// <summary>
/// What a chart shows of a pivot table: its items and results, but no totals of any kind. A group that is folded away is one point. It all comes from the table, not from its cells: there totals and
/// empty lines stand between them. Measured with Excel 2024, about 130 tables (see <c>PivotChartExcelTests</c>).
/// </summary>
internal sealed class PivotPoints
{
    /// <summary>More series than this no chart can have; Excel leaves out the rest as well.</summary>
    public const int MostSeries = 255;

    private const int Nowhere = -2;

    private readonly PivotLayout _layout;

    /// <param name="most">So many points are enough, for a small picture.</param>
    public PivotPoints(PivotLayout layout, int most = int.MaxValue)
    {
        _layout = layout;
        Series = [.. Ends(false).Take(MostSeries)];
        Points = [.. Ends(true).Take(most)];
        Levels = NamesOf(Points);
    }

    public IReadOnlyList<PivotEnd> Series { get; }

    public IReadOnlyList<PivotEnd> Points { get; }

    /// <summary>The names of the points, the innermost first. The name of a group stands at its first point only.</summary>
    public IReadOnlyList<IReadOnlyList<string?>> Levels { get; }

    public PivotLayout Layout => _layout;

    /// <summary>What stands in the table for a series and a point; empty where there is nothing. A chart knows one error only, and a word for "nothing" is one for it, too.</summary>
    public CellValue Value(int series, int point) => _layout.At(_layout.HeadingRows + Points[point].At, _layout.LabelColumns + Series[series].At).Value is var v && (v.IsNumber || v.IsEmpty) ? v : ErrorCode.NA;

    // ---- In other languages ----

    private static readonly CultureInfo[] Others = [.. new[] { "en-US", "en-GB", "de-DE", "fr-FR", "" }.Select(CultureInfo.GetCultureInfo)];

    /// <summary>Another program may call an item so: a day in another order, a word for true, for an error, or for nothing in another language.</summary>
    private bool MayMean((int Field, int Place) at, string word)
    {
        if (at.Place < 0 || _layout.Setup.Fields[at.Field] is var field && field.Entries[at.Place].Caption is not null)
        {
            return false;
        }
        var value = _layout.ItemAt(field, at.Place).Value;
        if (_layout.ItemAt(field, at.Place).IsDate)
        {
            return _layout.FormatOf(field, _layout.ItemAt(field, at.Place)) is var f && (f is BuiltInFormats.ShortDate or BuiltInFormats.ShortDateTime || !PivotData.IsDateFormat(f)) && Serial.ToDateTime(value.Number + (_layout.IsFrom1904 ? Serial.Offset1904 : 0) + (0.5 / 86400)) is { } day
                && Others.Prepend(_layout.Culture).Any(c => DateTime.TryParse(word, c, DateTimeStyles.None, out var said) && Math.Abs((said - day).TotalMinutes) <= 1);
        }
        var upper = word.ToUpperInvariant();
        return value.IsEmpty || value.IsBool && (value.Bool ? upper is "TRUE" or "IGAZ" or "WAHR" or "VRAI" : upper is "FALSE" or "HAMIS" or "FALSCH" or "FAUX") || value.IsError && word.StartsWith('#');
    }

    /// <summary>A series may be called so by a program in another language.</summary>
    public bool MayCall(int series, string word)
    {
        var end = Series[series];
        if (end.Items.Count == 0)
        {
            // The word for the only result, or for all there is.
            return end.Value is null && word.Length > 0;
        }
        var (these, those) = (end.Name.Split(" - "), word.Split(" - "));
        return end.Value is null && these.Length == those.Length && these.Length == end.Items.Count && Enumerable.Range(0, these.Length).All(i => these[i] == those[i] || MayMean(end.Items[i], those[i]));
    }

    /// <summary>The same for a point at one of the levels (<see cref="Levels"/>).</summary>
    public bool MayName(int level, int point, string word)
    {
        var line = _layout.Rows[Points[point].At];
        var at = Levels.Count - 1 - level;
        var levels = _layout.Setup.Axis(true);
        return line.Kind == PivotLineKind.Grand || at >= 0 && at <= line.Level && at < levels.Count && levels[at] != PivotTable.Values && MayMean((levels[at], line.Path[at]), word);
    }

    // ---- Where it stands in the sheet ----

    private int FirstRow(Area body) => Math.Min(body.Row1 + _layout.HeadingRows, body.Row2);

    private int ColumnOf(Area body, int series) => body.Col1 + _layout.LabelColumns + Series[series].At;

    public Area NameArea(Area body, int series) => new(body.Row1, ColumnOf(body, series), body.Row1 + Math.Max(1, _layout.HeadingRows) - 1, ColumnOf(body, series));

    /// <summary>All rows are named, those with totals among them: that is how Excel says it.</summary>
    public Area ValueArea(Area body, int series) => new(FirstRow(body), ColumnOf(body, series), body.Row2, ColumnOf(body, series));

    public Area PointArea(Area body) => new(FirstRow(body), body.Col1, body.Row2, body.Col1 + Math.Max(1, _layout.LabelColumns) - 1);

    public (int Row, int Col) CellOf(Area body, int series, int point) => (body.Row1 + _layout.HeadingRows + Points[point].At, ColumnOf(body, series));

    /// <summary>The cell with the name of the only value: what the whole chart is about. Null when there are several, or none is named.</summary>
    public (int Row, int Col)? ValueCell(Area body)
    {
        if (_layout.Setup.Several)
        {
            return null;
        }
        for (var r = 0; r <= Math.Min(_layout.HeadingRows, _layout.Height - 1); r++)
        {
            for (var c = 0; c <= Math.Min(_layout.LabelColumns, _layout.Width - 1); c++)
            {
                if (_layout.At(r, c).Role == PivotRole.ValueHeading)
                {
                    return (body.Row1 + r, body.Col1 + c);
                }
            }
        }
        return null;
    }

    // ---- What there is ----

    private List<PivotEnd> Ends(bool down)
    {
        var levels = _layout.Setup.Axis(down);
        var lines = down ? _layout.Rows : _layout.Columns;
        var ends = Enumerable.Range(0, lines.Count).Where(i => IsEnd(lines[i], levels)).ToList();
        if (ends.Count == 0)
        {
            // The filters have left nothing: then the totals are all there is.
            ends = [.. Enumerable.Range(0, lines.Count).Where(i => lines[i].Kind == PivotLineKind.Grand)];
        }
        return [.. ends.Select(i => EndOf(i, lines[i], levels))];
    }

    /// <summary>Nothing of the table lies below the line: it is no total, and no heading of a group that is open.</summary>
    private bool IsEnd(PivotLine line, IReadOnlyList<int> levels)
    {
        if (line.Kind != PivotLineKind.Item)
        {
            return false;
        }
        if (levels.Count == 0 || line.Level == levels.Count - 1)
        {
            return true;
        }
        var values = -1;
        for (var i = 0; i < levels.Count; i++)
        {
            values = levels[i] == PivotTable.Values ? i : values;
        }
        // The names of the values right below the last field open nothing.
        bool IsFolded(int level) => levels[level] is >= 0 and var f && !(values == level + 1 && values == levels.Count - 1) && line.Path[level] is >= 0 and var place && _layout.Setup.Fields[f].Entries[place].Folded;
        return IsFolded(line.Level) || line.Level == values && Enumerable.Range(0, line.Level).Any(IsFolded);
    }

    private string? NameAt(PivotLine line, int level, IReadOnlyList<int> levels) => level > line.Level || line.Path[level] == PivotLine.Skipped ? null
        : levels[level] == PivotTable.Values ? _layout.Setup.Values[line.Path[level]].Name : _layout.NameOf(_layout.Setup.Fields[levels[level]], line.Path[level], inChart: true);

    private PivotEnd EndOf(int at, PivotLine line, IReadOnlyList<int> levels)
    {
        if (line.Kind == PivotLineKind.Grand)
        {
            var several = levels.Contains(PivotTable.Values);
            return new PivotEnd(at, several ? _layout.Words.Of(PivotWord.GrandOf, _layout.Setup.Values[line.Value].Name) : _layout.Words[PivotWord.Grand], [], several ? line.Value : null) { Key = "all " + (several ? line.Value : 0), Loose = "all" };
        }
        if (levels.Count == 0)
        {
            // What an only series is called, whatever its value is.
            return WithKeys(new PivotEnd(at, _layout.Words[PivotWord.Result], [], null) { Of = OnlyValue(levels) });
        }
        var items = new List<(int, int)>();
        int? value = null;
        for (var i = 0; i <= line.Level; i++)
        {
            if (levels[i] == PivotTable.Values)
            {
                value = line.Path[i];
            }
            else
            {
                items.Add((levels[i], line.Path[i]));
            }
        }
        return WithKeys(new PivotEnd(at, string.Join(" - ", Enumerable.Range(0, line.Level + 1).Select(i => NameAt(line, i, levels) ?? "")), items, value) { Of = value is { } v ? _layout.Setup.Values[v].Name : OnlyValue(levels) });
    }

    private string? OnlyValue(IReadOnlyList<int> levels) => _layout.Setup.Several || ReferenceEquals(levels, _layout.Setup.Rows) ? null : _layout.Setup.Values[0].Name;

    private static PivotEnd WithKeys(PivotEnd end)
    {
        var loose = string.Join(' ', end.Items.OrderBy(i => i.Field).Select(i => $"{i.Field}:{i.Place}"));
        return end with { Loose = loose, Key = loose + "\n" + end.Of };
    }

    /// <summary>The same ends with the numbers their fields and items have in a table that has been worked out anew; what has gone from it has no key.</summary>
    /// <param name="fields">Where its fields are now; null when they are where they were.</param>
    /// <param name="moved">For each old field where its items are now.</param>
    public static IReadOnlyList<PivotEnd> Follow(IReadOnlyList<PivotEnd> ends, IReadOnlyDictionary<int, int>? fields, IReadOnlyDictionary<int, int[]> moved)
    {
        (int, int) Now((int Field, int Place) i) => ((fields is null ? i.Field : fields.GetValueOrDefault(i.Field, Nowhere)), i.Place >= 0 && moved.GetValueOrDefault(i.Field) is { } places ? i.Place < places.Length && places[i.Place] is >= 0 and var p ? p : Nowhere : i.Place);
        return [.. ends.Select(e =>
        {
            var items = e.Items.Select(Now).ToList();
            return items.Exists(i => i.Item1 == Nowhere || i.Item2 == Nowhere) ? e with { Items = items, Key = "\r", Loose = "\r" } : items.Count == 0 ? e : WithKeys(e with { Items = items });
        })];
    }

    private List<IReadOnlyList<string?>> NamesOf(IReadOnlyList<PivotEnd> points)
    {
        var levels = _layout.Setup.Axis(true);
        if (levels.Count == 0 || points.Count == 0 || _layout.Rows[points[0].At].Kind == PivotLineKind.Grand)
        {
            return [[.. points.Select(p => p.Name)]];
        }
        var names = levels.Select(_ => new string?[points.Count]).ToArray();
        for (var p = 0; p < points.Count; p++)
        {
            var (line, before) = (_layout.Rows[points[p].At], p > 0 ? _layout.Rows[points[p - 1].At] : null);
            var same = before is not null;
            for (var i = 0; i < levels.Count; i++)
            {
                same = same && i <= line.Level == (i <= before!.Level) && (i > line.Level || line.Path[i] == before.Path[i]);
                // The innermost ones are always told.
                names[i][p] = same && i < levels.Count - 1 ? null : NameAt(line, i, levels);
            }
        }
        // Where all groups are folded away, there is no level for what is in them.
        var last = levels.Count - 1;
        while (last > 0 && names[last].All(n => n is null))
        {
            last--;
        }
        return [.. names.Take(last + 1).Reverse()];
    }
}
