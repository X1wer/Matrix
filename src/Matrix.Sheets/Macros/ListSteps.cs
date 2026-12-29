// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;
using Matrix.Common.Forms;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Macros;

/// <summary>A column to sort by. What is not said is not written, so that recordings made before there was a choice stay as they are.</summary>
public readonly record struct SortBy(ColumnRef Column, bool Descending)
{
    public SortOn? On { get; init; }

    public Rgb? Color { get; init; }

    public IReadOnlyList<string>? Order { get; init; }

    public bool? MatchCase { get; init; }

    public bool? TextAsNumbers { get; init; }
}

public sealed record SortStep(IReadOnlyList<SortBy> By, bool Header) : MacroStep
{
    /// <summary>The columns were put in order, by what stands in some rows.</summary>
    public bool? Across { get; init; }

    internal override void Play(Player p)
    {
        var list = p.List(this, Header);
        var across = Across == true;
        p.Editor.Sort(list.Sheet, list.Area, [.. By.Select(b => new SortKey(!across ? p.Column(list, b.Column) : b.Column.At < list.Area.Rows ? b.Column.At : throw new EditRefusedException("refused.macroColumn", b.Column.At + 1), b.Descending)
        {
            On = b.On ?? SortOn.Values, Color = b.Color, Order = b.Order, MatchCase = b.MatchCase == true, TextAsNumbers = b.TextAsNumbers == true,
        })], Header, across);
    }

    internal override bool IsSound() => base.IsSound() && By.Count is > 0 and <= 64 && By.All(b => IsColumn(b.Column) && (b.Order is null || b.Order.Count is > 0 and <= MostWords && b.Order.All(w => w is { Length: > 0 and <= MaxText })));

    /// <summary>More words than this no order of one's own has.</summary>
    public const int MostWords = 1000;
}

/// <summary>The filter buttons put on a list, or taken away.</summary>
public sealed record FilterButtonsStep(bool Shown) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        var table = p.Book.TableAt(sheet, area.Row1, area.Col1);
        // The button is one for both; what was meant is known, so it is never done the other way round.
        if (Shown != sheet.Filters.Any(f => f.Table?.Part == table?.Part))
        {
            p.Editor.ToggleFilter(sheet, area);
        }
    }
}

/// <summary>What a filtered column shows; without a choice everything.</summary>
public sealed record FilterStep(ColumnRef Column, FilterChoice? Choice) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        if (sheet.Filters.FirstOrDefault(f => f.Area.Overlaps(area)) is not { Filter: not null } found)
        {
            throw new EditRefusedException("refused.macroFilter", A1.Range(area));
        }
        p.Editor.SetFilter(sheet, found.Area, found.Table, p.Column(new ListPlace(sheet, found.Area, true), Column), Choice);
    }

    internal override bool IsSound() => base.IsSound() && IsColumn(Column) && (Choice is null || (Choice.Values is null || Choice.Values.Count <= 100_000 && Choice.Values.All(v => v is { Length: <= MaxText }))
        && Choice.Rules.Count <= 2 && Choice.Rules.All(r => r is { Value.Length: <= MaxText } && Operators.Contains(r.Operator))
        && (Choice.Days is null || Choice.Days.Count <= 100_000 && Choice.Days.All(d => d.IsSound())) && Choice.Top is null or { Count: >= 1 and <= TopChoice.Most } && (Choice.Period is null || FilterChoice.IsPeriod(Choice.Period))
        && (Choice.Values is not null || Choice.Rules.Count > 0 || Choice.Top is not null || Choice.Period is not null || Choice.Color is not null));

    private static readonly string[] Operators = ["equal", "notEqual", "greaterThan", "greaterThanOrEqual", "lessThan", "lessThanOrEqual"];
}

/// <summary>The filters of the sheet show everything again.</summary>
public sealed record ShowAllStep : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.ShowAll(p.Sheet(this));
}

public sealed record RefilterStep : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.Refilter(p.Sheet(this));
}

/// <summary>The texts of a column taken apart.</summary>
/// <param name="Plan">How.</param>
/// <param name="List">The list the column is in.</param>
/// <param name="Header">Whether it has a header.</param>
/// <param name="Insert">New columns are put in when something stands to the right.</param>
public sealed record SplitStep(SplitPlan Plan, Area List, bool Header, bool Insert) : MacroStep
{
    internal override IEnumerable<(string On, Area Area)> Sources() => [(On, List)];

    internal override void Play(Player p)
    {
        var (sheet, column) = p.Place(this);
        p.Editor.SplitText(new ListPlace(sheet, p.Place(this, On, List).Area, Header), column with { Col2 = column.Col1 }, Plan, Insert);
    }

    internal override bool IsSound() => base.IsSound() && Plan.Marks.Length <= 50 && Plan.Other.Length <= 100 && Plan.Marks.Length + Plan.Other.Length > 0;
}

/// <summary>The rows that say something again taken out of a list.</summary>
/// <param name="Columns">The columns looked at.</param>
/// <param name="Header">Whether the list has a header.</param>
public sealed record RemoveRepeatsStep(IReadOnlyList<ColumnRef> Columns, bool Header) : MacroStep
{
    internal override void Play(Player p) => p.Editor.RemoveRepeats(Find(p, this, Columns, Header));

    internal static Repeats Find(Player p, MacroStep step, IReadOnlyList<ColumnRef> columns, bool header)
    {
        var list = p.List(step, header);
        return p.Editor.FindRepeats(list, [.. columns.Select(c => p.Column(list, c)).Distinct()]);
    }

    internal override bool IsSound() => base.IsSound() && Columns.Count <= 1000 && Columns.All(IsColumn);
}

/// <summary>The list on a new sheet, every row only once.</summary>
public sealed record CopyUniqueStep(IReadOnlyList<ColumnRef> Columns, bool Header, string Name, string Made) : MacroStep
{
    internal override void Play(Player p) => p.Made(Made, p.Editor.CopyWithoutRepeats(RemoveRepeatsStep.Find(p, this, Columns, Header), Name));

    internal override bool IsSound() => base.IsSound() && Columns.Count <= 1000 && Columns.All(IsColumn) && Name.Length is > 0 and <= 31 && Made.Length is > 0 and <= 31;
}

public sealed record SubtotalsStep(ColumnRef GroupBy, GroupUnit Unit, TotalKind Kind, IReadOnlyList<ColumnRef> Columns, bool Sort, bool Header) : MacroStep
{
    internal override void Play(Player p)
    {
        var list = p.List(this, Header);
        p.Editor.AddSubtotals(list, new SubtotalPlan(p.Column(list, GroupBy), Kind, [.. Columns.Select(c => p.Column(list, c)).Distinct()]) { Unit = Unit, Sort = Sort });
    }

    internal override bool IsSound() => base.IsSound() && IsColumn(GroupBy) && Columns.Count is > 0 and <= 1000 && Columns.All(IsColumn) && Editor.SubtotalKinds.Contains(Kind);
}

public sealed record RemoveSubtotalsStep(bool Header) : MacroStep
{
    internal override void Play(Player p) => p.Editor.RemoveSubtotals(p.List(this, Header));
}

/// <summary>"How much in each category" on a new sheet.</summary>
public sealed record SummaryStep(ColumnRef GroupBy, GroupUnit Unit, ColumnRef? Values, TotalKind Kind, bool Header, string Name, string Made) : MacroStep
{
    internal override void Play(Player p)
    {
        var list = p.List(this, Header);
        p.Made(Made, p.Editor.AddSummary(list, new SummaryPlan(p.Column(list, GroupBy), Unit, Values is { } v ? p.Column(list, v) : null, Kind), Name));
    }

    internal override bool IsSound() => base.IsSound() && IsColumn(GroupBy) && (Values is not { } v || IsColumn(v)) && Kind is TotalKind.Sum or TotalKind.Average or TotalKind.Count && Name.Length is > 0 and <= 31 && Made.Length is > 0 and <= 31;
}

/// <summary>The answer to a question about a table on a new sheet; the columns are known by their names.</summary>
public sealed record QueryStep(RecordQuery Query, string Name, string Title, string Made) : MacroStep
{
    internal override void Play(Player p) => p.Made(Made, p.Editor.AddQuery(p.Table(this), Query, Name, Title));

    internal override bool IsSound() => base.IsSound() && Query is { Fields.Count: > 0 and <= 1000, Conditions.Count: <= 100 } && Query.Fields.Concat(Query.Conditions.Select(c => c?.Field)).All(f => f is { Column.Length: > 0 and <= 255, Through.Length: <= 255 })
        && Query.Conditions.All(c => c.Value is { Length: <= 1000 } && Enum.IsDefined(c.Test)) && Title.Length <= 2000 && Name.Length is > 0 and <= 31 && Made.Length is > 0 and <= 31;
}

// ---- Tables ----

public sealed record TableStep(bool Header, TableDress? Dress, string Made) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        p.MadeTable(Made, p.Editor.MakeTable(sheet, area, Header, Dress));
    }

    internal override bool IsSound() => base.IsSound() && Made.Length is > 0 and <= 255 && Dress is not { Style.Length: > 255 };
}

/// <summary>A table back to plain cells. In the steps about tables <see cref="MacroStep.At"/> begins with the table itself.</summary>
public sealed record PlainTableStep(bool KeepLook) : MacroStep
{
    internal override void Play(Player p) => p.Editor.MakePlain(p.Table(this), KeepLook);
}

public sealed record RenameTableStep(string Name) : MacroStep
{
    internal override void Play(Player p) => p.Editor.RenameTable(p.Table(this), Name);

    internal override bool IsSound() => base.IsSound() && Name.Length is > 0 and <= 255;
}

public sealed record DressTableStep(TableDress Dress) : MacroStep
{
    internal override void Play(Player p) => p.Editor.SetTableDress(p.Table(this), Dress);

    internal override bool IsSound() => base.IsSound() && Dress is not { Style.Length: > 255 };
}

public sealed record TotalsRowStep(bool Shown) : MacroStep
{
    internal override void Play(Player p) => p.Editor.SetTotalsRow(p.Table(this), Shown);
}

public sealed record TotalStep(ColumnRef Column, TotalKind Kind) : MacroStep
{
    internal override void Play(Player p)
    {
        var table = p.Table(this);
        p.Editor.SetTotal(table, p.Column(new ListPlace(table.Sheet, table.Area, table.HeaderRows > 0), Column), Kind);
    }

    internal override bool IsSound() => base.IsSound() && IsColumn(Column) && Kind != TotalKind.Custom;
}

/// <summary>Rows put into a table or taken out of it; the second place says which.</summary>
public sealed record TableRowsStep(bool Insert) : MacroStep
{
    internal override void Play(Player p)
    {
        var table = p.Table(this);
        var rows = p.Place(this, On, At[1]).Area;
        if (Insert)
        {
            p.Editor.InsertTableRows(table, rows.Row1, rows.Rows);
        }
        else
        {
            p.Editor.DeleteTableRows(table, rows.Row1, rows.Row2);
        }
    }

    internal override bool IsSound() => base.IsSound() && At.Count == 2;
}

/// <summary>A table with other rows and columns: the second place.</summary>
public sealed record ResizeTableStep : MacroStep
{
    internal override void Play(Player p) => p.Editor.ResizeTable(p.Table(this), p.Place(this, On, At[1]).Area);

    internal override bool IsSound() => base.IsSound() && At.Count == 2;
}

// ---- Pivot tables ----

public readonly record struct PivotColumn(ColumnRef Column, PivotUnit? Unit = null, double Step = 0)
{
    /// <summary>The name of the field with groups put together by hand.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Hand { get; init; }

    /// <summary>Months or quarters without their years.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Alone { get; init; }

    internal bool IsSound() => Editor.IsPivotColumn(Column) && double.IsFinite(Step) && Enum.IsDefined(Unit ?? 0) && Hand is not { Length: 0 or > 255 };
}

public readonly record struct PivotResult(ColumnRef Column, PivotFunction Function, PivotShow Show = PivotShow.Plain)
{
    /// <summary>The name of a calculated field; the column says nothing then.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Own { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PivotAgainst? Base { get; init; }
}

/// <summary>What a result is held against, where it is not the usual.</summary>
public sealed record PivotAgainst(PivotColumn Along, string? Item, bool Next);

/// <summary>The totals under the groups of a column.</summary>
public sealed record PivotKinds(PivotColumn By, IReadOnlyList<PivotFunction> Kinds);

/// <summary>What a pivot table leaves out of one of its columns.</summary>
public sealed record PivotHidden(PivotColumn By, IReadOnlyList<string> Names);

/// <summary>What a pivot table shows, with the names of the columns.</summary>
public sealed record PivotSpec(IReadOnlyList<PivotColumn> Rows, IReadOnlyList<PivotColumn> Columns, IReadOnlyList<PivotColumn> Filters, IReadOnlyList<PivotResult> Values, IReadOnlyList<PivotHidden> Hidden, bool LargestFirst, PivotTop? Top = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PivotKinds>? Totals { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ValuesDown { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ValuesAt { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool KeepsOrder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool KeepsFilters { get; init; }

    internal static PivotSpec Of(PivotPlan plan, IReadOnlyList<string> names)
    {
        ColumnRef Ref(int c) => new(c, names.ElementAtOrDefault(c) is { Length: > 0 } n ? n : null);
        PivotColumn By(PivotBy b) => new(Ref(b.Column), b.Unit, b.Step) { Hand = b.Hand, Alone = b.Alone };
        return new PivotSpec([.. plan.Rows.Select(By)], [.. plan.Columns.Select(By)], [.. plan.Filters.Select(By)],
            [.. plan.Values.Select(v => new PivotResult(v.Own is null ? Ref(v.Column) : new ColumnRef(0), v.Function, v.Show) { Own = v.Own, Base = v.Base is { } b ? new PivotAgainst(By(b.Along), b.Item, b.Next) : null })],
            [.. plan.Hidden.Select(h => new PivotHidden(By(h.Key), [.. h.Value.Order(StringComparer.Ordinal)]))], plan.LargestFirst, plan.Top)
        {
            Totals = plan.Totals is { } totals ? [.. totals.Select(t => new PivotKinds(By(t.Key), t.Value))] : null, ValuesDown = plan.ValuesDown, ValuesAt = plan.ValuesAt, KeepsOrder = plan.KeepsOrder, KeepsFilters = plan.KeepsFilters,
        };
    }

    internal PivotPlan Plan(IReadOnlyList<string> names)
    {
        int At(ColumnRef c)
        {
            if (c.Name is not { } name)
            {
                return c.At < names.Count ? c.At : throw new EditRefusedException("refused.macroColumn", c.At + 1);
            }
            bool Is(string n) => string.Equals(n.Trim(), name.Trim(), StringComparison.CurrentCultureIgnoreCase);
            return c.At < names.Count && Is(names[c.At]) ? c.At : names.ToList().FindIndex(Is) is >= 0 and var i ? i : throw new EditRefusedException("refused.macroColumn", name);
        }
        PivotBy By(PivotColumn b) => new(At(b.Column), b.Unit, b.Step) { Hand = b.Hand, Alone = b.Alone };
        var hidden = new Dictionary<PivotBy, IReadOnlySet<string>>();
        foreach (var h in Hidden)
        {
            hidden[By(h.By)] = h.Names.ToHashSet();
        }
        return new PivotPlan
        {
            Rows = [.. Rows.Select(By)], Columns = [.. Columns.Select(By)], Filters = [.. Filters.Select(By)], Hidden = hidden, LargestFirst = LargestFirst, Top = Top, ValuesDown = ValuesDown, ValuesAt = ValuesAt, KeepsOrder = KeepsOrder, KeepsFilters = KeepsFilters,
            Values = [.. Values.Select(v => new PivotAsk(v.Own is null ? At(v.Column) : -1, v.Function, v.Show) { Own = v.Own, Base = v.Base is { } b ? new PivotBase(By(b.Along), b.Item, b.Next) : null })],
            Totals = Totals?.DistinctBy(t => t.By).ToDictionary(t => By(t.By), t => t.Kinds),
        };
    }

    internal bool IsSound()
    {
        return Rows.Count + Columns.Count + Filters.Count + Values.Count <= 500 && Rows.Concat(Columns).Concat(Filters).All(b => b.IsSound()) && (Top is null or { Count: >= 1 }) && ValuesAt is null or (>= 0 and <= 500)
            && Values.All(v => Editor.IsPivotColumn(v.Column) && Enum.IsDefined(v.Function) && Enum.IsDefined(v.Show) && v.Own is not { Length: 0 or > 255 } && (v.Base is null || v.Base.Along.IsSound() && v.Base.Item is not { Length: > 32_767 }))
            && Hidden.Count <= 500 && Hidden.All(h => h is { Names.Count: <= 100_000 } && h.By.IsSound() && h.Names.All(n => n is { Length: <= 32_767 })) && (Totals is null || Totals.Count <= 500 && Totals.All(t => t is { Kinds.Count: <= 20 } && t.By.IsSound() && t.Kinds.All(Enum.IsDefined)));
    }
}

/// <summary>A pivot table of a list, on a sheet of its own or beside the list.</summary>
public sealed record PivotStep(PivotSpec Spec, string Name, string Made) : MacroStep
{
    /// <summary>The first cell on the sheet that is called <see cref="Made"/>; without it a new sheet is made.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? To { get; init; }

    internal override void Play(Player p)
    {
        var source = p.Editor.PivotSourceOf(p.List(this, true));
        var plan = Spec.Plan(source.Names);
        if (To is null)
        {
            p.Made(Made, p.Editor.AddPivot(source, plan, Name).Table.Sheet);
            return;
        }
        _ = A1.TryRange(To, out var cell);
        var (sheet, now) = p.Place(this, Made, cell, false);
        p.Editor.AddPivot(source, plan, Name, (sheet, new CellPos(now.Row1, now.Col1)));
    }

    internal override bool IsSound() => base.IsSound() && Spec.IsSound() && Name.Length is > 0 and <= 31 && Made.Length is > 0 and <= 31 && (To is null || To.Length <= 20 && A1.TryRange(To, out var cell) && cell.IsSingle);
}

/// <summary>The parts of a group of a pivot table folded away, or shown again; without an item those of all groups of the field.</summary>
public sealed record FoldPivotStep(string Field, string? Item, bool Folded) : MacroStep
{
    internal override void Play(Player p) => p.Editor.FoldPivot(p.Pivot(this), Field, Item, Folded);

    internal override bool IsSound() => base.IsSound() && Field.Length is > 0 and <= 32_767 && Item is not { Length: > 32_767 };
}

public sealed record ChangePivotStep(PivotSpec Spec) : MacroStep
{
    internal override void Play(Player p)
    {
        var table = p.Pivot(this);
        p.Editor.ChangePivot(table, Spec.Plan(p.Editor.SourceOf(table).Names));
    }

    internal override bool IsSound() => base.IsSound() && Spec.IsSound();
}

/// <summary>The pivot tables worked out anew: one of them, or (without a place) all on the sheet.</summary>
public sealed record RefreshPivotsStep : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        if (At.Count > 0)
        {
            p.Editor.RefreshPivot(p.Pivot(this));
            return;
        }
        var sheet = p.Sheet(this);
        foreach (var part in sheet.Pivots.All.Select(t => t.Part).ToList())
        {
            if (sheet.Pivots.All.FirstOrDefault(t => t.Part == part) is { } table && p.Editor.PivotProblem(table) is null && p.Editor.IsPivotOld(table))
            {
                p.Editor.RefreshPivot(table);
            }
        }
    }
}

/// <summary>Entries of a column of a pivot table put together under a name.</summary>
public sealed record GroupPivotStep(string Column, IReadOnlyList<string> Items, string Name) : MacroStep
{
    /// <summary>The group that is changed; null for a new one, or for entries that go into one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Old { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Hand { get; init; }

    internal override void Play(Player p) => p.Editor.GroupPivot(p.Pivot(this), Column, Items, Name, Hand, Old);

    internal override bool IsSound() => base.IsSound() && Editor.AreNames(Column, Name) && Editor.AreItems(Items) && Hand is not { Length: 0 or > 255 } && Old is not { Length: 0 or > 32_767 };
}

/// <summary>Entries taken out of their groups; without anything named all groups of the column.</summary>
public sealed record UngroupPivotStep(string Column) : MacroStep
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Group { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Items { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Hand { get; init; }

    internal override void Play(Player p) => p.Editor.UngroupPivot(p.Pivot(this), Column, Group, Items, Hand);

    internal override bool IsSound() => base.IsSound() && Editor.AreNames(Column) && Group is not { Length: 0 or > 32_767 } && (Items is null || Editor.AreItems(Items)) && Hand is not { Length: 0 or > 255 };
}

public sealed record RenamePivotGroupStep(string Column, string Group, string Name) : MacroStep
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Hand { get; init; }

    internal override void Play(Player p) => p.Editor.RenamePivotGroup(p.Pivot(this), Column, Group, Name, Hand);

    internal override bool IsSound() => base.IsSound() && Editor.AreNames(Column, Group, Name) && Hand is not { Length: 0 or > 255 };
}

/// <summary>A calculated field of a pivot table: a new one, or another formula or name for one that is there.</summary>
/// <param name="Formula">In the way of a file.</param>
public sealed record PivotFieldStep(string? Old, string Name, string Formula) : MacroStep
{
    internal override void Play(Player p) => p.Editor.SetPivotField(p.Pivot(this), Old, Name, Formula);

    internal override bool IsSound() => base.IsSound() && Editor.AreNames(Name) && Old is not { Length: 0 or > 255 } && Formula is { Length: > 0 and <= 8192 };
}

public sealed record RemovePivotFieldStep(string Name) : MacroStep
{
    internal override void Play(Player p) => p.Editor.RemovePivotField(p.Pivot(this), Name);

    internal override bool IsSound() => base.IsSound() && Editor.AreNames(Name);
}

/// <summary>What a field of a pivot table leaves out; null: nothing.</summary>
public sealed record ChoosePivotStep(string Field, IReadOnlyList<string>? Hidden) : MacroStep
{
    internal override void Play(Player p)
    {
        // What is not there any more cannot be left out.
        var table = p.Pivot(this);
        p.Editor.ChoosePivot(table, Field, Hidden is null ? null : [.. Hidden.Intersect(Editor.ItemsOf(table, Field).Select(i => i.Name))]);
    }

    internal override bool IsSound() => base.IsSound() && Field.Length is > 0 and <= 32_767 && (Hidden is null || Hidden.Count <= 1_000_000 && Hidden.All(n => n is { Length: <= 32_767 }));
}

/// <summary>A chart that shows a pivot table and follows it.</summary>
/// <param name="Title">Its heading; empty for none, null for the name of the only value.</param>
public sealed record PivotChartStep(Charts.ChartForm Form, string? Title, DrawingPlace Place, string Made) : MacroStep
{
    internal override void Play(Player p)
    {
        var table = p.Pivot(this);
        var sheet = table.Sheet;
        var index = p.Editor.AddPivotChart(table, Form, Title, p.PlaceNow(this, Place, true));
        p.MadeObject(sheet, Made, Files.Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name);
    }

    internal override bool IsSound() => base.IsSound() && ObjectStep.IsSound(Place) && Made.Length <= 255 && Title is not { Length: > MaxText } && Enum.IsDefined(Form.Kind) && Enum.IsDefined(Form.Stacking);
}

public sealed record DeletePivotStep : MacroStep
{
    internal override void Play(Player p) => p.Editor.DeletePivot(p.Pivot(this));
}

public sealed record PlainPivotStep : MacroStep
{
    internal override void Play(Player p) => p.Editor.MakePivotPlain(p.Pivot(this));
}
