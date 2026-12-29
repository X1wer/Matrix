// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>
/// A pivot table this program understands. Before anything of one is worked out anew, it is worked out from the copy of
/// the old data the file has; only if every cell comes out exactly as it stands on the sheet are its settings taken for
/// understood. So a table with a setting this program reads wrongly is left alone instead of being spoiled.
/// </summary>
internal sealed class PivotCase
{
    private readonly Dictionary<int, string> _formats = [];

    private PivotCase(PivotTable table, PivotSetup setup, PivotData data)
    {
        (Table, Setup, Data) = (table, setup, data);
        var book = table.Sheet.Book;
        Words = new PivotWords(book.Culture.TwoLetterISOLanguageName == "hu");
        foreach (var (name, word) in new[] { ("grandTotalCaption", PivotWord.Grand), ("rowHeaderCaption", PivotWord.Rows), ("colHeaderCaption", PivotWord.Columns), ("dataCaption", PivotWord.Values) })
        {
            if ((string?)table.Xml.Attribute(name) is { Length: > 0 } own)
            {
                Words.Set(word, TableInfo.Unescape(own));
            }
        }
        Layout = new PivotLayout(setup, data, Words, FormatOf, book);
    }

    private PivotCase(PivotCase other, PivotSetup setup) => (Table, Setup, Data, Words, Layout, _formats) = (other.Table, setup, other.Data, other.Words, other.Layout, other._formats);

    /// <summary>The same table, described in another way.</summary>
    internal PivotCase With(PivotSetup setup) => new(this, setup);

    public PivotTable Table { get; }

    public PivotSetup Setup { get; }

    /// <summary>The data as it was when the table was worked out last.</summary>
    public PivotData Data { get; }

    public PivotWords Words { get; }

    public PivotLayout Layout { get; }

    /// <summary>The formats of fields the table gives none for: all of their entries are looked at, and every name asks.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> _found = new();

    /// <summary>What charts show of it.</summary>
    public PivotPoints Points => _points ??= new PivotPoints(Layout);

    private PivotPoints? _points;

    public string FormatOf(int field) => _formats.GetValueOrDefault(field) ?? _found.GetOrAdd(field, n => Setup.Fields[n] is { Group: null, Column: >= 0 } f && f.Entries.Any(e => Data.Columns[f.Column].Items[e.Item].IsDate) ? DayFormat(f) : "General");

    /// <summary>The names of days that stand nowhere by themselves, only in "2026-01-05 average".</summary>
    private string DayFormat(PivotField f) => f.FormatNumber is { } number && Table.Sheet.Book.Styles.FormatOf(number) is { } format && PivotData.IsDateFormat(format) ? format : BuiltInFormats.ShortDate;

    /// <summary>Understands a table or says why not.</summary>
    public static PivotCase Of(PivotTable table)
    {
        var setup = PivotSetup.Read(table);
        var data = PivotData.FromCache(table) ?? throw new EditRefusedException("pivot.cannot.noData");
        foreach (var f in setup.Fields.Where(f => f is { Group: null, Column: >= 0, Entries.Count: > 0 }))
        {
            if (f.Entries.Any(e => e.Item >= data.Columns[f.Column].Items.Count))
            {
                throw new EditRefusedException("pivot.cannot.items");
            }
        }
        // The file does not say of groups that they have gone, only of entries.
        foreach (var f in setup.Fields.Where(f => f is { Group.ByHand: true, Entries.Count: > 0 }).ToList())
        {
            var used = PivotEntries.Used(data.Columns[f.Column], f.Group!);
            setup = setup with { Fields = [.. setup.Fields.Select(x => x.Number != f.Number ? x : x with { Entries = [.. f.Entries.Select(e => e with { Missing = e.Item < used.Length && !used[e.Item] })] })] };
        }
        var made = new PivotCase(table, setup, data);
        made.Compare();
        PivotColours.Check(table, made.Layout);
        return made;
    }

    private EditRefusedException Differs(int row, int column) => new("pivot.cannot.differs", A1.Cell(row, column));

    private void Compare()
    {
        var (sheet, body) = (Table.Sheet, Table.Body);
        if (Layout.Height != body.Rows || Layout.Width != body.Cols)
        {
            throw Differs(body.Row1, body.Col1);
        }
        if (Setup.Pages.Count > 0 != Table.PageCells is not null)
        {
            throw Differs(body.Row1, body.Col1);
        }
        // How numbers and days are written as names has to be known before "2026.01.05 total" can be recognised.
        for (var r = 0; r < Layout.Height; r++)
        {
            for (var c = 0; c < (r < Layout.HeadingRows ? Layout.Width : Layout.LabelColumns); c++)
            {
                if (Layout.At(r, c) is { Role: PivotRole.RowLabel or PivotRole.ColumnLabel, Value.IsNumber: true, Word: PivotWord.None } cell)
                {
                    _formats.TryAdd(cell.Field, sheet.Book.Styles[sheet.StyleAt(body.Row1 + r, body.Col1 + c)].Format);
                }
            }
        }
        for (var r = 0; r < Layout.Height; r++)
        {
            for (var c = 0; c < Layout.Width; c++)
            {
                Compare(Layout.At(r, c), body.Row1 + r, body.Col1 + c);
            }
        }
        for (var p = 0; p < Setup.Pages.Count; p++)
        {
            var (name, choice) = Layout.Page(p);
            Compare(name, Table.PageCells!.Value.Row1 + p, body.Col1);
            Compare(choice, Table.PageCells.Value.Row1 + p, body.Col1 + 1);
        }
    }

    private void Compare(PivotCell expected, int row, int column)
    {
        var sheet = Table.Sheet;
        if (sheet.Cells.Get(row, column) is { Formula: not null })
        {
            throw Differs(row, column);
        }
        var stored = sheet.ValueAt(row, column);
        if (stored is { IsText: true, Text.Length: 0 })
        {
            stored = CellValue.Empty;
        }
        if (expected.Word != PivotWord.None)
        {
            var tail = expected.Tail ?? "";
            if (!stored.IsText || !stored.Text.EndsWith(tail, StringComparison.Ordinal) || !Words.Learn(expected.Word, expected.Argument, stored.Text[..^tail.Length])
                // Days and numbers as names may have got another format since; the totals still say them in the old one.
                && !(expected.Argument is not null && _formats.ContainsKey(expected.Field) && Words.Fits(expected.Word, stored.Text[..^tail.Length])))
            {
                throw Differs(row, column);
            }
            return;
        }
        var value = expected.Value is { IsText: true, Text.Length: 0 } ? CellValue.Empty : expected.Value;
        if (!Same(stored, value, expected.Role == PivotRole.Value && expected.Field >= 0 && expected.Field < Layout.Sizes.Length ? Layout.Sizes[expected.Field] : 0) && !(expected.Role != PivotRole.Value && LooksSame(stored, value, row, column)))
        {
            throw Differs(row, column);
        }
    }

    /// <summary>The same but for the last digits, in which two programs that add up in a different order may differ.</summary>
    internal static bool Same(CellValue stored, CellValue expected, double size) => stored.Kind == expected.Kind && stored.Kind switch
    {
        ValueKind.Number => Math.Abs(stored.Number - expected.Number) <= 1e-9 * Math.Max(Math.Abs(stored.Number), Math.Abs(expected.Number)) + 1e-14 * size,
        ValueKind.Text => stored.Text == expected.Text,
        _ => stored == expected,
    };

    /// <summary>A name written as a text where this program has a number (or "TRUE" for a truth value).</summary>
    private bool LooksSame(CellValue stored, CellValue expected, int row, int column)
    {
        if (stored.IsEmpty || expected.IsEmpty)
        {
            return false;
        }
        if (stored.IsText && expected.IsText)
        {
            // The list of names may have another spelling of the same one ("Alma" and "alma").
            return string.Equals(stored.Text, expected.Text, StringComparison.OrdinalIgnoreCase);
        }
        var format = NumberFormat.For(Table.Sheet.Book.Styles[Table.Sheet.StyleAt(row, column)].Format);
        string Text(CellValue v) => format.Format(v, Table.Sheet.Book.Culture, Table.Sheet.Book.Date1904).Text;
        return Text(stored) == Text(expected);
    }
}

/// <summary>
/// The formats of the cells of a pivot table. A cell that is still there after the table has been worked out anew keeps
/// its own; a new one gets what others of its kind have.
/// </summary>
internal sealed class PivotFormats
{
    /// <summary>What a cell is, but for which item it belongs to.</summary>
    private readonly record struct Slot(PivotRole Role, PivotLineKind Down, int DownLevel, PivotFunction? DownFunction, PivotLineKind Across, int AcrossLevel, PivotFunction? AcrossFunction, int Level, string Of);

    private readonly Dictionary<Slot, int> _usual = [];
    private readonly Dictionary<(PivotRole, PivotLineKind, int), int> _alike = [];
    private readonly Dictionary<(Slot, string, string), int> _own = [];

    public PivotFormats(PivotCase of)
    {
        var (layout, sheet, body) = (of.Layout, of.Table.Sheet, of.Table.Body);
        var seen = new Dictionary<Slot, Dictionary<int, int>>();
        for (var r = 0; r < layout.Height; r++)
        {
            for (var c = 0; c < layout.Width; c++)
            {
                var slot = SlotOf(layout, r, c, layout.At(r, c));
                var style = sheet.StyleAt(body.Row1 + r, body.Col1 + c);
                if (!seen.TryGetValue(slot, out var styles))
                {
                    seen[slot] = styles = [];
                }
                styles[style] = styles.GetValueOrDefault(style) + 1;
            }
        }
        foreach (var (slot, styles) in seen)
        {
            _usual[slot] = styles.MaxBy(s => s.Value).Key;
            _alike.TryAdd((slot.Role, slot.Down, slot.Role == PivotRole.RowLabel ? slot.Level : 0), _usual[slot]);
        }
        for (var r = 0; r < layout.Height; r++)
        {
            for (var c = 0; c < layout.Width; c++)
            {
                var slot = SlotOf(layout, r, c, layout.At(r, c));
                var style = sheet.StyleAt(body.Row1 + r, body.Col1 + c);
                if (style != _usual[slot])
                {
                    _own[(slot, KeyOf(layout, r, true), KeyOf(layout, c, false))] = style;
                }
            }
        }
        for (var p = 0; p < of.Setup.Pages.Count; p++)
        {
            var row = of.Table.PageCells!.Value.Row1 + p;
            var (name, choice) = layout.Page(p);
            Pages[(PivotRole.PageName, layout.Setup.Fields[name.Field].Source)] = sheet.StyleAt(row, body.Col1);
            Pages[(PivotRole.PageValue, layout.Setup.Fields[choice.Field].Source)] = sheet.StyleAt(row, body.Col1 + 1);
        }
    }

    public Dictionary<(PivotRole, string), int> Pages { get; } = [];

    private static Slot SlotOf(PivotLayout layout, int row, int column, in PivotCell cell)
    {
        var down = row < layout.HeadingRows ? null : layout.Rows[row - layout.HeadingRows];
        var across = column < layout.LabelColumns ? null : layout.Columns[column - layout.LabelColumns];
        var of = cell.Role is PivotRole.Value or PivotRole.ValueHeading && cell.Field >= 0 ? layout.Setup.Values[cell.Field].Name : cell.Field >= 0 && cell.Role is PivotRole.RowLabel or PivotRole.ColumnLabel ? layout.Setup.Fields[Math.Max(0, cell.Field)].Source : "";
        return new Slot(cell.Role, down?.Kind ?? PivotLineKind.Item, down is null ? -1 - row : down.Level, down?.Function, across?.Kind ?? PivotLineKind.Item, across is null ? -1 - column : across.Level, across?.Function, cell.Level, of);
    }

    /// <summary>The items a row or column belongs to, by name, so they are found again when their numbers change.</summary>
    private static string KeyOf(PivotLayout layout, int index, bool down)
    {
        var at = index - (down ? layout.HeadingRows : layout.LabelColumns);
        if (at < 0)
        {
            return "";
        }
        var line = down ? layout.Rows[at] : layout.Columns[at];
        var levels = layout.Setup.Axis(down);
        return string.Join('\n', line.Path.Select((p, i) => p == PivotLine.Skipped ? "" : levels[i] == PivotTable.Values ? layout.Setup.Values[p].Name : layout.Setup.Fields[levels[i]].Source + "\t" + layout.NameOf(layout.Setup.Fields[levels[i]], p)));
    }

    /// <summary>The format of a cell; <paramref name="exact"/> is false when it only is one of a similar cell.</summary>
    public int? At(PivotLayout layout, int row, int column, in PivotCell cell, out bool exact)
    {
        var slot = SlotOf(layout, row, column, cell);
        exact = true;
        if (_own.Count > 0 && _own.TryGetValue((slot, KeyOf(layout, row, true), KeyOf(layout, column, false)), out var own))
        {
            return own;
        }
        if (_usual.TryGetValue(slot, out var usual))
        {
            return usual;
        }
        exact = false;
        return _alike.TryGetValue((slot.Role, slot.Down, slot.Role == PivotRole.RowLabel ? slot.Level : 0), out var like) || _alike.TryGetValue((slot.Role, slot.Down, 0), out like) ? like : null;
    }
}
