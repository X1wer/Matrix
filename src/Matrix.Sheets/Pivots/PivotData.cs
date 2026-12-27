// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>A value as pivot tables tell them apart: texts whatever the case of their letters, days apart from numbers.</summary>
public readonly struct PivotItem(CellValue value, bool isDate = false) : IEquatable<PivotItem>
{
    /// <summary>Days with a time are told apart by whole seconds, for the file has no more of them: two of the same second would damage it.</summary>
    public CellValue Value { get; } = isDate && value.IsNumber ? Math.Round(value.Number * 86400) / 86400 : value;

    public bool IsDate { get; } = isDate && value.IsNumber;

    public bool Equals(PivotItem other) => Value.Kind == other.Value.Kind && IsDate == other.IsDate && (Value.IsText ? string.Equals(Value.Text, other.Value.Text, StringComparison.OrdinalIgnoreCase) : Value.Equals(other.Value));

    public override bool Equals(object? obj) => obj is PivotItem i && Equals(i);

    public override int GetHashCode() => Value.IsText ? StringComparer.OrdinalIgnoreCase.GetHashCode(Value.Text) : HashCode.Combine(Value, IsDate);

    public override string ToString() => Value.ToString();
}

/// <summary>A column of the data: every different value once, and for each row which of them it has.</summary>
public sealed class PivotColumn(string name)
{
    private readonly Dictionary<PivotItem, int> _known = [];
    private readonly List<PivotItem> _items = [];

    public string Name { get; } = name;

    public IReadOnlyList<PivotItem> Items => _items;

    public int[] Rows { get; internal set; } = [];

    /// <summary>The number of a value among the different ones; a new one is added at the end.</summary>
    internal int Add(PivotItem item)
    {
        if (!_known.TryGetValue(item, out var i))
        {
            _known[item] = i = _items.Count;
            _items.Add(item);
        }
        return i;
    }

    /// <summary>Takes a value over from the file, where the same one may (wrongly) be listed twice.</summary>
    internal void Append(PivotItem item)
    {
        _known.TryAdd(item, _items.Count);
        _items.Add(item);
    }

    public PivotItem At(int row) => _items[Rows[row]];

    /// <summary>For each value whether a row has it.</summary>
    internal bool[] Used()
    {
        var used = new bool[_items.Count];
        foreach (var i in Rows)
        {
            used[i] = true;
        }
        return used;
    }
}

/// <summary>What a pivot table is worked out from: the rows of a list, or the copy of them a file keeps.</summary>
public sealed class PivotData
{
    private PivotData(IReadOnlyList<PivotColumn> columns, int count) => (Columns, Count) = (columns, count);

    public IReadOnlyList<PivotColumn> Columns { get; }

    /// <summary>The number of rows.</summary>
    public int Count { get; }

    /// <summary>The number of rows without the empty ones at the end.</summary>
    public int FilledRows
    {
        get
        {
            var count = Count;
            while (count > 0 && Columns.All(c => c.At(count - 1).Value.IsEmpty))
            {
                count--;
            }
            return count;
        }
    }

    /// <summary>
    /// The names of the columns as Excel gives them: a name that comes twice gets a number. Without a name for each column
    /// there is no pivot table.
    /// </summary>
    internal static List<string> NamesOf(Editing.Editor editor, Sheet sheet, Area area)
    {
        var names = new List<string>();
        for (var c = area.Col1; c <= area.Col2; c++)
        {
            var text = editor.Shown(sheet, area.Row1, c).ReplaceLineEndings(" ").Trim();
            if (text.Length == 0)
            {
                throw new EditRefusedException("pivot.noName", A1.Cell(area.Row1, c));
            }
            text = text.Length > 200 ? text[..200] : text;
            var free = text;
            for (var n = 2; names.Contains(free, StringComparer.OrdinalIgnoreCase); n++)
            {
                free = text + n.ToString(CultureInfo.InvariantCulture);
            }
            names.Add(free);
        }
        return names;
    }

    /// <param name="sheet">The sheet with the list.</param>
    /// <param name="area">The list with the names of its columns above it.</param>
    /// <param name="names">The names of the columns.</param>
    /// <param name="before">The values a column had before, by its number; they keep their places.</param>
    internal static PivotData From(Sheet sheet, Area area, IReadOnlyList<string> names, Func<int, IReadOnlyList<PivotItem>?>? before = null)
    {
        var book = sheet.Book;
        var end = Math.Min(area.Row2, Math.Max(sheet.UsedArea.Row2, area.Row1));
        // Of the empty rows of whole columns one is enough: they all are the same.
        var count = end - area.Row1 + (area.Row2 > end ? 1 : 0);
        var columns = names.Select(n => new PivotColumn(n)).ToList();
        for (var c = 0; c < columns.Count; c++)
        {
            foreach (var item in before?.Invoke(c) ?? [])
            {
                columns[c].Append(item);
            }
            columns[c].Rows = new int[count];
            Array.Fill(columns[c].Rows, -1);
        }
        var dates = new Dictionary<int, bool>();
        bool IsDate(int style)
        {
            if (!dates.TryGetValue(style, out var yes))
            {
                dates[style] = yes = IsDateFormat(book.Styles[style].Format);
            }
            return yes;
        }
        if (end > area.Row1)
        {
            foreach (var (row, col, given) in book.Calculator.ValuesIn(sheet, area with { Row1 = area.Row1 + 1, Row2 = end }))
            {
                var v = Known(given);
                var column = columns[col - area.Col1];
                column.Rows[row - area.Row1 - 1] = column.Add(new PivotItem(v, v.IsNumber && v.Number is >= 0 and < Serial.Max + 1 && IsDate(sheet.StyleAt(row, col))));
            }
        }
        foreach (var column in columns)
        {
            for (var r = 0; r < count; r++)
            {
                if (column.Rows[r] < 0)
                {
                    column.Rows[r] = column.Add(default);
                }
            }
        }
        return new PivotData(columns, count);
    }

    /// <summary>A format that shows a day; one that only shows the time does not make a number a date.</summary>
    internal static bool IsDateFormat(string code) => NumberFormat.For(code) is { IsDate: true } f && f.Code.IndexOfAny(['y', 'Y', 'd', 'D', 'm', 'M']) >= 0 && !f.Code.Contains('[')
        && (f.Code.IndexOfAny(['y', 'Y', 'd', 'D']) >= 0 || f.Code.IndexOfAny(['h', 'H', 's', 'S']) < 0);

    // ---- The copy in the file ----

    /// <summary>Reads the copy of the data; null when the file has none.</summary>
    internal static PivotData? FromCache(PivotTable table)
    {
        if (table is not { Cache: { } cache, CachePart: { } part } || table.Package.RelOfKind(part, "pivotCacheRecords") is not { } rel || table.Package.Reader(rel.Target) is not { } reader)
        {
            return null;
        }
        var columns = new List<PivotColumn>();
        foreach (var field in Child(cache, "cacheFields")?.Elements() ?? [])
        {
            if (!Sheet.Flag(field, "databaseField", true))
            {
                continue;
            }
            var column = new PivotColumn(TableInfo.Unescape((string?)field.Attribute("name") ?? ""));
            foreach (var e in Child(field, "sharedItems")?.Elements() ?? [])
            {
                column.Append(Read(e.Name.LocalName, (string?)e.Attribute("v"), table.Sheet.Book.Date1904));
            }
            columns.Add(column);
        }
        var rows = columns.Select(_ => new List<int>()).ToList();
        var count = 0;
        using (reader)
        {
            var at = -1;
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }
                if (reader.LocalName == "r" && reader.Depth == 1)
                {
                    if (at >= 0 && at != columns.Count)
                    {
                        return null;
                    }
                    at = 0;
                    count++;
                }
                else if (reader.Depth == 2 && at >= 0)
                {
                    if (at >= columns.Count)
                    {
                        return null;
                    }
                    var v = reader.GetAttribute("v");
                    if (reader.LocalName == "x")
                    {
                        if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) || i >= columns[at].Items.Count)
                        {
                            return null;
                        }
                        rows[at].Add(i);
                    }
                    else
                    {
                        rows[at].Add(columns[at].Add(Read(reader.LocalName, v, table.Sheet.Book.Date1904)));
                    }
                    at++;
                }
            }
            if (at >= 0 && at != columns.Count)
            {
                return null;
            }
        }
        for (var c = 0; c < columns.Count; c++)
        {
            columns[c].Rows = [.. rows[c]];
        }
        return new PivotData(columns, count);
    }

    internal static XElement? Child(XElement? e, string name) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == name);

    /// <summary>A value as the cache writes it: n, s, d, b, e or m (nothing).</summary>
    internal static PivotItem Read(string kind, string? v, bool date1904)
    {
        switch (kind)
        {
            case "n" when double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n):
                return new PivotItem(n);
            case "s":
                return new PivotItem(TableInfo.Unescape(v ?? ""));
            case "d" when ReadDate(v) is { } d:
                return new PivotItem(d - (date1904 ? Serial.Offset1904 : 0), true);
            case "b":
                return new PivotItem(v is "1" or "true");
            case "e":
                return new PivotItem(Errors.TryParse(v ?? "", out var e) ? e : ErrorCode.Value);
            default:
                return default;
        }
    }

    /// <summary>"2026-01-31T00:00:00" as a number (counted from 1900).</summary>
    internal static double? ReadDate(string? v) => DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? Math.Round(Serial.From(d), 9) : null;

    /// <summary>The names of the elements, with what stands in them; the reverse of <see cref="Read"/>.</summary>
    internal static (string Kind, string? Text) Write(PivotItem item, bool date1904) => item.Value.Kind switch
    {
        ValueKind.Number when item.IsDate => ("d", WriteDate(item.Value.Number + (date1904 ? Serial.Offset1904 : 0))),
        ValueKind.Number => ("n", item.Value.Number.ToString("R", CultureInfo.InvariantCulture)),
        ValueKind.Text => ("s", TableInfo.Escape(item.Value.Text.Length > 32767 ? item.Value.Text[..32767] : item.Value.Text)),
        ValueKind.Bool => ("b", item.Value.Bool ? "1" : "0"),
        ValueKind.Error => ("e", Errors.Name(Known(item.Value).Error)),
        _ => ("m", null),
    };

    /// <summary>The newer errors (#SPILL!, #CALC!) are not known in the data of a pivot table: with one of them the whole file is a damaged one for Excel.</summary>
    private static CellValue Known(CellValue v) => v is { IsError: true, Error: > ErrorCode.GettingData } ? ErrorCode.Value : v;

    internal static string WriteDate(double serial)
    {
        // Rounded to whole seconds: the fraction of a day never is exact.
        var d = Serial.ToDateTime(serial) ?? new DateTime(1900, 1, 1);
        d = new DateTime((d.Ticks + (TimeSpan.TicksPerSecond / 2)) / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);
        return d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
    }
}
