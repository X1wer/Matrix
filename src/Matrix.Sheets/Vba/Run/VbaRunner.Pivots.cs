// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// A pivot table as a macro has it. Excel lets one be put together piece by piece, and shows something after each of them; here a table only comes into being with its first result, so until
/// then (<see cref="IsWaiting"/>) only the plan is kept.
/// </summary>
internal sealed class VbaPivot(Sheet sheet, string name) : VbaObject
{
    public override VbaClass Class => VbaClasses.PivotTable;

    public override Workbook On => Sheet.Book;

    public override bool IsSame(VbaObject other) => other is VbaPivot p && (ReferenceEquals(p, this) || p.Part is not null && p.Part == Part);

    public Sheet Sheet { get; } = sheet;

    /// <summary>The part of the file it is described in; null as long as there is none.</summary>
    public string? Part { get; set; }

    public string Name { get; set; } = name;

    /// <summary>The list it is to be made from.</summary>
    public PivotSource? Source { get; set; }

    /// <summary>When its list was looked at last (see <see cref="VbaRunner.Touch"/>).</summary>
    public long SourceAt { get; set; } = -1;

    /// <summary>What has become of the places of its results: whoever holds one of them follows.</summary>
    public List<Func<int, int?>> Moves { get; } = [];

    /// <summary>The same for the columns of its list, when that was read again and has others; -2 for one that is gone.</summary>
    public List<Func<int, int>> Shifts { get; } = [];

    /// <summary>The first cell of it, without its filters.</summary>
    public CellPos At { get => Place?.Area.TopLeft ?? field; init; }

    /// <summary>The same while there is none yet, and the cells of its list: what is put in or taken out meanwhile moves them.</summary>
    public VbaRange? Place { get; init; }

    public VbaRange? List { get; init; }

    public PivotPlan Plan { get; set; } = new();

    public PivotLook Look { get; set; } = new();

    /// <summary>It has no result yet, or none any more.</summary>
    public bool IsWaiting { get; set; }

    public bool IsGone { get; set; }

    /// <summary>This macro has made it.</summary>
    public bool IsNew { get; init; }
}

/// <summary>A field of a pivot table (a column of its list), or one of its results.</summary>
/// <param name="of">The table.</param>
/// <param name="column">Which column of the list; -1 for a calculated one.</param>
/// <param name="value">Which of the results; null for the field itself.</param>
internal sealed class VbaPivotField(VbaPivot of, int column, int? value) : VbaObject
{
    public override VbaClass Class => VbaClasses.PivotField;

    public override Workbook On => of.On;

    public VbaPivot Of => of;

    public int Column
    {
        get
        {
            for (; _seen < of.Shifts.Count; _seen++)
            {
                _column = _column < 0 ? _column : of.Shifts[_seen](_column);
            }
            return _column >= -1 ? _column : throw new VbaError(1004);
        }
    }

    private int _column = column;
    private int _seen = of.Shifts.Count;

    /// <summary>The result it stands for, as it was asked for: its place may change.</summary>
    public int? Value
    {
        get
        {
            for (; _since < of.Moves.Count; _since++)
            {
                _value = _value is { } at ? of.Moves[_since](at) : null;
            }
            return _value;
        }
        set => (_value, _since) = (value, of.Moves.Count);
    }

    private int? _value = value;
    private int _since = of.Moves.Count;

    /// <summary>The name of a calculated field.</summary>
    public string? Own { get; init; }

    public override IEnumerator<object?>? Each(VbaRunner runner) => null;
}

/// <summary>A list of fields, of items, or one item.</summary>
internal sealed class VbaPivotPart(VbaClass of, VbaPivot table, VbaPivotField? about = null, string name = "") : VbaObject
{
    public override VbaClass Class => of;

    public override Workbook On => table.On;

    public VbaPivot Table => table;

    public VbaPivotField? Field => about;

    public string Name => name;

    public override IEnumerator<object?>? Each(VbaRunner runner) => of == VbaClasses.PivotItems ? runner.ItemsOf(about!).Select(i => (object?)new VbaPivotPart(VbaClasses.PivotItem, table, about, i.Name)).ToList().GetEnumerator()
        : of == VbaClasses.PivotFields ? runner.FieldsOf(table, name).Cast<object?>().ToList().GetEnumerator() : null;
}

/// <summary>Where a pivot table gets its data from: cells of the same workbook.</summary>
internal sealed class VbaPivotCache(VbaRange? cells, VbaPivot? table) : VbaObject
{
    public override VbaClass Class => VbaClasses.PivotCache;

    public override Workbook? On => cells?.On ?? table?.On;

    public VbaRange? Cells => cells;

    public VbaPivot? Table => table;
}

/// <summary>Pivot tables of cells of the same workbook, for macros. No connection, no other file, no query.</summary>
public sealed partial class VbaRunner
{
    private readonly List<VbaPivot> _pivots = [];

    // ---- Which ones ----

    internal List<VbaPivot> PivotsOn(Sheet sheet)
    {
        foreach (var t in sheet.Pivots.All)
        {
            if (!_pivots.Exists(p => p.Part == t.Part))
            {
                _pivots.Add(new VbaPivot(sheet, t.Name) { Part = t.Part, At = t.Body.TopLeft });
            }
        }
        // Excel counts them from the last one made to the first.
        return [.. _pivots.Where(p => p.Sheet == sheet && !p.IsGone && (p.Part is null || sheet.Pivots.All.Any(t => t.Part == p.Part))).Reverse()];
    }

    internal VbaPivot PivotAt(Sheet sheet, object? index)
    {
        var all = PivotsOn(sheet);
        return (Plain(index) is string name ? all.Find(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) : Int(index) is >= 1 and var n && n <= all.Count ? all[n - 1] : null) ?? throw new VbaError(1004);
    }

    internal PivotTable TableOf(VbaPivot p) => p.IsGone ? throw new VbaError(1004) : p.IsWaiting || p.Part is null ? throw Unsupported("PivotTable (0 DataFields)") : p.Sheet.Pivots.All.FirstOrDefault(t => t.Part == p.Part) ?? throw new VbaError(1004);

    private T OnLists<T>(Func<T> work)
    {
        Editor.TakesListsAsTheyAre = true;
        try
        {
            return work();
        }
        catch (EditRefusedException e) when (e.Key is "pivot.allHidden" or "pivot.nameTaken" or "pivot.twice")
        {
            // Excel refuses the same.
            throw new VbaError(1004);
        }
        finally
        {
            Editor.TakesListsAsTheyAre = false;
        }
    }

    internal PivotSource SourceOf(VbaPivot p)
    {
        if (p is { Part: null, List: { } list, Source: { } before } && list.Area is var now && now != before.Area)
        {
            p.Source = OnLists(() => Editor.PivotSourceOf(new ListPlace(list.Sheet, now, true)));
            if (now.Rows != before.Area.Rows || !p.Source.Names.SequenceEqual(before.Names))
            {
                throw new MacroRefusedException("macro.vba.pivotOld", p.Name);
            }
        }
        return SourceNow(p);
    }

    private PivotSource SourceNow(VbaPivot p)
    {
        if (p.Part is not null && p.SourceAt != _touches)
        {
            // Cells were changed or moved since: the columns may be others, and the plan counts them by their places.
            var before = p.Source;
            p.Source = null;
            p.SourceAt = _touches;
            p.Source = OnLists(() => Editor.SourceOf(p.Sheet.Pivots.All.First(t => t.Part == p.Part)));
            if (before is not null && !before.Names.SequenceEqual(p.Source.Names))
            {
                throw new MacroRefusedException("macro.vba.pivotOld", p.Name);
            }
        }
        return p.Source ??= OnLists(() => Editor.SourceOf(p.Sheet.Pivots.All.First(t => t.Part == p.Part)));
    }

    /// <summary>What it shows, as a plan.</summary>
    internal PivotPlan PlanOf(VbaPivot p)
    {
        if (p.IsGone)
        {
            throw new VbaError(1004);
        }
        if (p.IsWaiting || p.Part is null)
        {
            return p.Plan;
        }
        Refresh();
        WorkGuard.Tick(1000);
        return OnLists(() =>
        {
            var plan = Editor.PlanOf(TableOf(p), SourceOf(p), out var why);
            return plan ?? throw why!;
        });
    }

    // ---- Making and changing ----

    /// <summary>So many tables may be begun without a result.</summary>
    private const int MostWaiting = 200;

    internal VbaPivot AddPivot(VbaPivotCache cache, object? to, string? name)
    {
        var cells = cache.Cells ?? throw Unsupported("PivotCache.CreatePivotTable");
        var place = to as VbaRange ?? RangeNumbered(Text(to), Active);
        if (place.On != cells.On)
        {
            throw Unsupported("TableDestination:=Workbooks");
        }
        var (sheet, at) = (place.Sheet, place.Area.TopLeft);
        if (_pivots.Count(p => p is { IsWaiting: true, IsGone: false }) >= MostWaiting)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        WorkGuard.Tick(_pivots.Count);
        if (name is { Length: 0 or > 255 } || name is not null && PivotsOn(sheet).Exists(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new VbaError(1004);
        }
        Refresh();
        var source = OnLists(() => Editor.PivotSourceOf(new ListPlace(cells.Sheet, cells.Area.Rows > 1 ? cells.Area : throw new VbaError(1004), true)));
        if (source.Area.Row2 < cells.Area.Row2 && source.Table is null && !cells.Area.IsWholeCols)
        {
            // Empty rows at the end would be a group of their own in Excel.
            throw Unsupported("SourceData (Empty)");
        }
        if (name is null)
        {
            var used = Book.Sheets.SelectMany(PivotsOn).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            name = Enumerable.Range(1, used.Count + 1).Select(i => (IsHungarian ? "Kimutatás" : "PivotTable") + Whole(i)).First(n => !used.Contains(n));
        }
        // As Excel makes them: all fields down in one column, a line of its own for each group.
        var made = new VbaPivot(sheet, name) { Source = source, At = at, Place = Cells(sheet, Area.Of(at.Row, at.Col)), List = cells.With(source.Area), IsWaiting = true, IsNew = true, Look = new PivotLook { Name = name, Form = (true, true), MayLackRows = true } };
        _pivots.Add(made);
        // The empty frame Excel shows as long as it has no fields.
        Changed(sheet, new Area(at.Row, at.Col, Math.Min(at.Row + 17, A1.MaxRows - 1), Math.Min(at.Col + 2, A1.MaxCols - 1)));
        return made;
    }

    /// <summary>Cells named as Excel names them for its pivot tables: "Sheet1!R1C1:R9C4".</summary>
    internal VbaRange RangeNumbered(string text, Sheet sheet)
    {
        var at = text.LastIndexOf('!');
        var parts = text[(at + 1)..].Split(':');
        (int Row, int Col)? One(string t) => t.Length < 20 && System.Text.RegularExpressions.Regex.Match(t, @"\A[RrSs](\d{1,7})[CcOo](\d{1,5})\z") is { Success: true } m && int.Parse(m.Groups[1].Value, English) is >= 1 and <= A1.MaxRows and var r && int.Parse(m.Groups[2].Value, English) is >= 1 and <= A1.MaxCols and var c ? (r - 1, c - 1) : null;
        if (parts.Length > 2 || One(parts[0]) is not { } first || One(parts[^1]) is not { } last)
        {
            return RangeOf(text, sheet);
        }
        // The sheet is looked up like in any other address: nothing outside of the workbook.
        var on = at < 0 ? sheet : RangeOf(text[..(at + 1)] + "A1", sheet).Sheet;
        return Cells(on, Checked(Math.Min(first.Row, last.Row), Math.Min(first.Col, last.Col), Math.Max(first.Row, last.Row), Math.Max(first.Col, last.Col)));
    }

    /// <summary>Carries out a change of the plan; without any result it waits for one.</summary>
    internal void Arrange(VbaPivot p, Func<PivotPlan, PivotPlan> change, PivotLook? look = null)
    {
        var plan = change(PlanOf(p));
        look = p.IsWaiting ? p.Look.Then(look ?? new PivotLook()) : look ?? new PivotLook();
        if (plan.Values.Count == 0)
        {
            (p.Plan, p.Look, p.IsWaiting) = (plan with { Look = null }, look, true);
            return;
        }
        Refresh();
        WorkGuard.Tick(2000);
        plan = plan with { Look = look with { MayLackRows = true, SaysAsExcel = p.IsNew } };
        if (p.Part is null)
        {
            var above = plan.Filters.Count > 0 ? plan.Filters.Count + 1 : 0;
            var done = OnLists(() => Editor.AddPivot(SourceOf(p), plan, "", (p.Sheet, new CellPos(Math.Max(0, p.At.Row - above), p.At.Col))));
            p.Part = done.Table.Part;
        }
        else
        {
            var table = p.Sheet.Pivots.All.FirstOrDefault(t => t.Part == p.Part) ?? throw new VbaError(1004);
            // Excel arranges what it remembers of the list; here the list is read again, so it has to be the same by now.
            if (OnLists(() => Editor.IsPivotOld(table)))
            {
                throw new MacroRefusedException("macro.vba.pivotOld", p.Name);
            }
            OnLists(() => Editor.ChangePivot(table, plan));
        }
        (p.IsWaiting, p.Look, p.Plan) = (false, new PivotLook(), new PivotPlan());
        Touch(p.Sheet, p.Sheet.Pivots.All.FirstOrDefault(t => t.Part == p.Part)?.Full ?? Area.Of(0, 0));
        _hand.IsUnsettled = true;
        TellPivot(p);
    }

    /// <summary>In Excel all of a pivot table, as it is afterwards, counts as changed, whatever was done to it.</summary>
    private void TellPivot(VbaPivot p)
    {
        if (p.Sheet.Pivots.All.FirstOrDefault(t => t.Part == p.Part)?.Full is { } all)
        {
            Changed(p.Sheet, all);
        }
    }

    /// <summary>"RefreshTable": the list is read again, exactly as large as it was said to be.</summary>
    internal void RefreshPivot(VbaPivot p)
    {
        if (p.IsWaiting || p.Part is null)
        {
            p.Source = p.Source is { } s ? OnLists(() => Editor.PivotSourceOf(new ListPlace(s.Sheet, s.Area, true))) : null;
            return;
        }
        Refresh();
        WorkGuard.Tick(2000);
        OnLists(() => Editor.RefreshPivot(TableOf(p)));
        foreach (var other in _pivots.Where(o => o is { Part: not null, IsGone: false, Source: not null }))
        {
            var before = other.Source!.Names;
            other.Source = null;
            if (other.Sheet.Pivots.All.Any(t => t.Part == other.Part) && SourceNow(other).Names is var now && !before.SequenceEqual(now))
            {
                other.Shifts.Add(c => now.ToList().FindIndex(n => n.Equals(before[c], StringComparison.OrdinalIgnoreCase)) is >= 0 and var at ? at : -2);
            }
        }
        Touch(p.Sheet, TableOf(p).Full);
        _hand.IsUnsettled = true;
        TellPivot(p);
    }

    internal void DeletePivot(VbaPivot p)
    {
        if (p.Part is not null)
        {
            Editor.DeletePivot(p.Sheet.Pivots.All.FirstOrDefault(t => t.Part == p.Part) ?? throw new VbaError(1004));
            Touch(p.Sheet, Area.Of(0, 0));
        }
        p.IsGone = true;
    }

    /// <summary>All of a table lies in cells that are cleared: in Excel it goes with them.</summary>
    internal void ClearPivots(VbaRange cells)
    {
        foreach (var p in PivotsOn(cells.Sheet).Where(p => p is { Part: not null, IsWaiting: false }).ToList())
        {
            if (cells.Areas.Any(a => a.Contains(TableOf(p).Full)))
            {
                DeletePivot(p);
            }
        }
    }

    /// <summary>A table that never got a result cannot stay as Excel would leave it, and nobody shall find out only later.</summary>
    private void CheckPivotsAreDone()
    {
        if (_pivots.Find(p => p is { IsWaiting: true, IsGone: false } && p.Sheet.Book.Sheets.Contains(p.Sheet)) is { } waiting)
        {
            throw new MacroRefusedException("macro.vba.pivotEmpty", waiting.Name);
        }
    }

    // ---- Fields and items ----

    internal static PivotBy ByOf(PivotPlan plan, int column) => plan.Rows.Concat(plan.Columns).Concat(plan.Filters).FirstOrDefault(b => b.Column == column) ?? new PivotBy(column);

    /// <summary>The names of the results, in their order.</summary>
    internal List<string> ValueNames(VbaPivot p)
    {
        if (!p.IsWaiting && p.Part is not null)
        {
            return [.. TableOf(p).Understand().Setup.Values.Select(v => v.Name)];
        }
        return [.. p.Plan.Values.Select((v, i) => p.Look.Values.GetValueOrDefault(i).Name ?? VbaClasses.ValueName(this, v.Function, v.Own ?? SourceOf(p).Names[v.Column]))];
    }

    internal VbaPivotField FieldNamed(VbaPivot p, object? index, string kind)
    {
        var plain = Plain(index);
        var all = FieldsOf(p, kind);
        if (plain is not string name)
        {
            return Int(plain) is >= 1 and var n && n <= all.Count ? all[n - 1] : throw new VbaError(1004);
        }
        return all.Find(f => NameOf(f).Equals(name, StringComparison.OrdinalIgnoreCase)) ?? (kind.Length == 0 ? FieldsOf(p, "data").Find(f => NameOf(f).Equals(name, StringComparison.OrdinalIgnoreCase)) : null) ?? throw new VbaError(1004);
    }

    /// <summary>The fields of a kind: "row", "column", "page", "data", "calculated", or all columns of the list.</summary>
    internal List<VbaPivotField> FieldsOf(VbaPivot p, string kind)
    {
        var plan = PlanOf(p);
        List<VbaPivotField> By(IReadOnlyList<PivotBy> bys) => [.. bys.Select(b => b is { Unit: null, Hand: null } ? new VbaPivotField(p, b.Column, null) : throw Unsupported("PivotFields (Group)"))];
        List<VbaPivotField> own = p.IsWaiting || p.Part is null ? [] : [.. Editor.PivotOwnFields(TableOf(p)).Select(f => new VbaPivotField(p, -1, null) { Own = f.Name })];
        return kind switch
        {
            "row" => By(plan.Rows), "column" => By(plan.Columns), "page" => By(plan.Filters), "data" => [.. plan.Values.Select((v, i) => new VbaPivotField(p, v.Column, i) { Own = v.Own })], "calculated" => own,
            _ => [.. SourceOf(p).Names.Select((_, i) => new VbaPivotField(p, i, null)), .. own],
        };
    }

    internal string NameOf(VbaPivotField f) => f.Value is { } v ? ValueNames(f.Of).ElementAtOrDefault(v) ?? throw new VbaError(1004) : f.Own ?? SourceOf(f.Of).Names[f.Column];

    internal IReadOnlyList<PivotChoice> ItemsOf(VbaPivotField f)
    {
        if (f.Column < 0 || f.Value is not null)
        {
            throw new VbaError(1004);
        }
        var plan = PlanOf(f.Of);
        if (!plan.Uses(f.Column) || f.Of.IsWaiting || f.Of.Part is null)
        {
            // What Excel lists of a field nobody sees is what it remembers, not what is there.
            throw Unsupported("PivotItems");
        }
        return OnLists(() => Editor.ChoicesOf(TableOf(f.Of), SourceOf(f.Of).Names[f.Column], ByOf(plan, f.Column))) ?? throw Unsupported("PivotItems");
    }

    internal void HideItems(VbaPivotField f, IReadOnlySet<string> hidden) => Arrange(f.Of, plan =>
    {
        var all = new Dictionary<PivotBy, IReadOnlySet<string>>(plan.Hidden);
        var by = ByOf(plan, f.Column);
        if (hidden.Count == 0)
        {
            all.Remove(by);
        }
        else
        {
            all[by] = hidden;
        }
        return plan with { Hidden = all };
    });
}
