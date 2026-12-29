// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>What "For Each" and "Count" go by.</summary>
internal enum VbaBy { Cells, Rows, Columns }

/// <summary>Cells of one sheet. They stay the same ones when rows or columns are put in or taken out before them.</summary>
internal sealed class VbaRange(VbaRunner runner, Sheet sheet, IReadOnlyList<Area> areas, VbaBy by = VbaBy.Cells) : VbaObject
{
    /// <summary>Pieces one of them can have: whatever is done with it is done for each.</summary>
    public const int MostAreas = 20_000;

    private IReadOnlyList<Area> _areas = areas.Count <= MostAreas ? areas : throw new EditRefusedException("refused.tooMany");
    private int _edits = runner.Edits;

    public override VbaClass Class => VbaClasses.Range;

    public override Workbook On => sheet.Book;

    public Sheet Sheet => runner.Alive(sheet);

    public VbaBy By { get; } = by;

    public IReadOnlyList<Area> Areas => _edits == runner.Edits ? _areas : _areas = runner.Moved(Sheet, _areas, ref _edits);

    public Area Area => Areas[0];

    public long Count
    {
        get
        {
            long n = 0;
            foreach (var a in Areas)
            {
                n += By switch { VbaBy.Rows => a.Rows, VbaBy.Columns => a.Cols, _ => a.Count };
            }
            return n;
        }
    }

    public VbaRange With(IReadOnlyList<Area> areas, VbaBy by = VbaBy.Cells) => new(runner, Sheet, areas, by);

    public VbaRange With(Area area, VbaBy by = VbaBy.Cells) => new(runner, Sheet, [area], by);

    public override IEnumerator<object?> Each(VbaRunner r) => All().GetEnumerator();

    private IEnumerable<object?> All()
    {
        // As it was when the loop began: rows that are deleted inside of it are a well-known trap in Excel, too.
        foreach (var a in Areas.ToList())
        {
            if (By == VbaBy.Rows)
            {
                for (var row = a.Row1; row <= a.Row2; row++)
                {
                    yield return With(a with { Row1 = row, Row2 = row }, VbaBy.Rows);
                }
            }
            else if (By == VbaBy.Columns)
            {
                for (var col = a.Col1; col <= a.Col2; col++)
                {
                    yield return With(a with { Col1 = col, Col2 = col }, VbaBy.Columns);
                }
            }
            else
            {
                for (var row = a.Row1; row <= a.Row2; row++)
                {
                    for (var col = a.Col1; col <= a.Col2; col++)
                    {
                        yield return With(Area.Of(row, col));
                    }
                }
            }
        }
    }
}

internal sealed class VbaSheet(Sheet sheet) : VbaObject
{
    private readonly Sheet _sheet = sheet;

    public override VbaClass Class => VbaClasses.Worksheet;

    public override Workbook On => _sheet.Book;

    /// <summary>It is an error to use one that was deleted.</summary>
    public Sheet Sheet => _sheet.Book.Sheets.Contains(_sheet) ? _sheet : throw new VbaError(424);

    public override bool IsSame(VbaObject other) => other is VbaSheet s && s._sheet == _sheet;
}

/// <summary>Something there is only one of, or that has nothing of its own to remember: a workbook, the application, a window.</summary>
/// <param name="of">What it is.</param>
/// <param name="book">The workbook it belongs to; null when it belongs to none.</param>
internal sealed class VbaPlain(VbaClass of, VbaBook? book = null) : VbaObject
{
    public override VbaClass Class => of;

    public override Workbook? On => book?.Book;

    public override bool IsSame(VbaObject other) => other is VbaPlain p && p.Class == Class && p.On == On;

    public override IEnumerator<object?>? Each(VbaRunner runner)
    {
        if (Class == VbaClasses.Sheets)
        {
            return (On ?? runner.Book).Sheets.Where(s => s.IsWorksheet).ToList().Select(s => (object?)new VbaSheet(s)).GetEnumerator();
        }
        if (Class == VbaClasses.UserForms)
        {
            return runner.Loaded.ToList().Select(f => (object?)f.Window.Thing).GetEnumerator();
        }
        if (Class == VbaClasses.Names)
        {
            var on = On ?? runner.Book;
            return VbaRunner.NamesOf(on).Select(n => (object?)new VbaPart(VbaClasses.Name, n.Name) { In = on }).ToList().GetEnumerator();
        }
        // Which other workbooks are open is nobody's business, and least of all that of a macro.
        return Class == VbaClasses.Workbooks || Class == VbaClasses.Windows ? throw VbaRunner.Unsupported("For Each " + Class.Name) : null;
    }
}

/// <summary>A part of something else: the font of cells, the tab of a sheet, one side of a border.</summary>
internal sealed class VbaPart(VbaClass of, object owner, int number = 0) : VbaObject
{
    public override VbaClass Class => of;

    /// <summary>For what is only known by its name: the workbook it is in.</summary>
    public Workbook? In { get; init; }

    public override Workbook? On => In ?? (owner as VbaObject)?.On;

    public VbaRange Range => (VbaRange)owner;

    /// <summary>What it is a part of.</summary>
    public object Owner => owner;

    /// <summary>For what belongs to a drawing: which one.</summary>
    public VbaDrawn Drawn => (VbaDrawn)owner;

    /// <summary>For the font of some letters: which.</summary>
    public VbaLetters? Letters => owner as VbaLetters;

    public Sheet Sheet => ((VbaSheet)owner).Sheet;

    /// <summary>What it is known by; a name can be given another one.</summary>
    public string Name
    {
        get => (string)owner;
        set => owner = value;
    }

    public VbaSorting Sorting => (VbaSorting)owner;

    public VbaSortField Field => (VbaSortField)owner;

    /// <summary>For what belongs to a window: the control it is a part of.</summary>
    public Forms.LiveControl Control => owner as Forms.LiveControl ?? throw new VbaError(438);

    /// <summary>Which side.</summary>
    public int Number { get; } = number;

    public override IEnumerator<object?>? Each(VbaRunner runner) => Class == VbaClasses.Areas ? Range.Areas.ToList().Select(a => (object?)Range.With(a)).GetEnumerator()
        : Class == VbaClasses.PivotTables ? runner.PivotsOn(Sheet).Cast<object?>().ToList().GetEnumerator()
        : Class == VbaClasses.Shapes ? runner.CountedOn(Sheet).Select(d => (object?)new VbaDrawn(VbaClasses.Shape, runner, Sheet, d.Id)).ToList().GetEnumerator()
        : Class == VbaClasses.ChartObjects ? VbaClasses.ChartsOn(runner, this).Cast<object?>().ToList().GetEnumerator()
        : Class == VbaClasses.SeriesCollection ? runner.SeriesOf(Drawn).Select(s => (object?)new VbaPart(VbaClasses.Series, Drawn, s.Series.Index)).ToList().GetEnumerator()
        : Class == VbaClasses.Controls ? Forms.LiveForm.Of(Control).ToList().Select(c => (object?)VbaWidget.For(c)).GetEnumerator()
        : Class == VbaClasses.Pages ? Control.Children.ToList().Select(c => (object?)VbaWidget.For(c)).GetEnumerator()
        : Class == VbaClasses.Tabs ? Enumerable.Range(0, Control.Look.Tabs.Count).ToList().Select(n => (object?)new VbaPart(VbaClasses.FormTab, Control, n)).GetEnumerator() : null;
}

/// <summary>What a sheet is going to be sorted by, in the way Excel records it.</summary>
internal sealed class VbaSorting(Sheet sheet) : VbaObject
{
    public override VbaClass Class => VbaClasses.Sort;

    public override Workbook On => Sheet.Book;

    public Sheet Sheet { get; } = sheet;

    public List<VbaSortField> Keys { get; } = [];

    public VbaRange? Range { get; set; }

    public int Header { get; set; } = 2;

    public bool MatchCase { get; set; }

    public bool IsAcross { get; set; }

    /// <summary>Taking away what to sort by takes the area along: Excel then does nothing until it is told again.</summary>
    public void Clear()
    {
        Keys.Clear();
        (Range, MatchCase) = (null, false);
    }
}

/// <summary>One of the things to sort by.</summary>
internal sealed class VbaSortField(VbaSorting of, VbaRange key) : VbaObject
{
    public override VbaClass Class => VbaClasses.SortField;

    public override Workbook On => of.Sheet.Book;

    public VbaSorting Of => of;

    public VbaRange Key { get; set; } = key;

    public bool Descending { get; set; }

    /// <summary>0: values, 1: colours of cells, 2: colours of letters.</summary>
    public int SortOn { get; set; }

    public Rgb? Color { get; set; }

    /// <summary>A text with commas, or the number of a list.</summary>
    public object? CustomOrder { get; set; }

    public bool TextAsNumbers { get; set; }
}

/// <summary>What a filter does with one column.</summary>
internal sealed class VbaFilter(Sheet sheet, int column) : VbaObject
{
    public override VbaClass Class => VbaClasses.Filter;

    public override Workbook On => sheet.Book;

    public Sheet Sheet => sheet;

    public int Column => column;
}

/// <summary>"New Collection": things in a row, some of them with a name.</summary>
internal sealed class VbaCollection : VbaObject
{
    private readonly List<(object? Value, string? Key)> _items = [];
    private readonly Dictionary<string, object> _keys = new(StringComparer.OrdinalIgnoreCase);

    public override VbaClass Class => VbaClasses.Collection;

    public int Count => _items.Count;

    public void Add(object? value, string? key, int at)
    {
        if (key is not null && !_keys.TryAdd(key, key))
        {
            throw new VbaError(457);
        }
        Formulas.WorkGuard.Tick(4 + (_items.Count - at) / 64);
        _items.Insert(at, (value, key));
    }

    /// <summary>Where it is, by its number from 1 or its name.</summary>
    public int Find(VbaRunner r, object? index)
    {
        if (index is string key)
        {
            Formulas.WorkGuard.Tick(_items.Count / 16);
            return _keys.ContainsKey(key) ? _items.FindIndex(i => string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase)) : throw new VbaError(5);
        }
        return r.Int(index) is var n && n >= 1 && n <= _items.Count ? n - 1 : throw new VbaError(9);
    }

    public object? this[int at] => _items[at].Value;

    public void Remove(int at)
    {
        if (_items[at].Key is { } key)
        {
            _keys.Remove(key);
        }
        _items.RemoveAt(at);
    }

    public IEnumerable<object?> Values => _items.Select(i => i.Value);

    public override IEnumerator<object?> Each(VbaRunner runner) => Values.ToList().GetEnumerator();
}

/// <summary>The last error the macro has caught.</summary>
internal sealed class VbaErr : VbaObject
{
    public override VbaClass Class => VbaClasses.Err;

    public int Number { get; set; }

    public string Description { get; set; } = "";

    public string Source { get; set; } = "";

    public void Set(int number, string text, string from) => (Number, Description, Source) = (number, text, from);

    public void Clear() => Set(0, "", "");
}
