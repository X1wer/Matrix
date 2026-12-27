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

public readonly record struct PivotColumn(ColumnRef Column, PivotUnit? Unit = null, double Step = 0);

public readonly record struct PivotResult(ColumnRef Column, PivotFunction Function, PivotShow Show = PivotShow.Plain);

/// <summary>What a pivot table leaves out of one of its columns.</summary>
public sealed record PivotHidden(PivotColumn By, IReadOnlyList<string> Names);

/// <summary>What a pivot table shows, with the names of the columns.</summary>
public sealed record PivotSpec(IReadOnlyList<PivotColumn> Rows, IReadOnlyList<PivotColumn> Columns, IReadOnlyList<PivotColumn> Filters, IReadOnlyList<PivotResult> Values, IReadOnlyList<PivotHidden> Hidden, bool LargestFirst, PivotTop? Top = null)
{
    internal static PivotSpec Of(PivotPlan plan, IReadOnlyList<string> names)
    {
        ColumnRef Ref(int c) => new(c, names.ElementAtOrDefault(c) is { Length: > 0 } n ? n : null);
        PivotColumn By(PivotBy b) => new(Ref(b.Column), b.Unit, b.Step);
        return new PivotSpec([.. plan.Rows.Select(By)], [.. plan.Columns.Select(By)], [.. plan.Filters.Select(By)], [.. plan.Values.Select(v => new PivotResult(Ref(v.Column), v.Function, v.Show))],
            [.. plan.Hidden.Select(h => new PivotHidden(By(h.Key), [.. h.Value.Order(StringComparer.Ordinal)]))], plan.LargestFirst, plan.Top);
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
        PivotBy By(PivotColumn b) => new(At(b.Column), b.Unit, b.Step);
        var hidden = new Dictionary<PivotBy, IReadOnlySet<string>>();
        foreach (var h in Hidden)
        {
            hidden[By(h.By)] = h.Names.ToHashSet();
        }
        return new PivotPlan { Rows = [.. Rows.Select(By)], Columns = [.. Columns.Select(By)], Filters = [.. Filters.Select(By)], Values = [.. Values.Select(v => new PivotAsk(At(v.Column), v.Function, v.Show))], Hidden = hidden, LargestFirst = LargestFirst, Top = Top };
    }

    internal bool IsSound()
    {
        static bool Column(ColumnRef c) => c.At is >= 0 and < A1.MaxCols && c.Name is not { Length: 0 or > 32_767 };
        return Rows.Count + Columns.Count + Filters.Count + Values.Count <= 500 && Rows.Concat(Columns).Concat(Filters).All(b => Column(b.Column) && double.IsFinite(b.Step) && Enum.IsDefined(b.Unit ?? 0)) && Values.All(v => Column(v.Column) && Enum.IsDefined(v.Function) && Enum.IsDefined(v.Show)) && Top is null or { Count: >= 1 }
            && Hidden.Count <= 500 && Hidden.All(h => h is { Names.Count: <= 100_000 } && Column(h.By.Column) && h.Names.All(n => n is { Length: <= 32_767 }));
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

public sealed record DeletePivotStep : MacroStep
{
    internal override void Play(Player p) => p.Editor.DeletePivot(p.Pivot(this));
}

public sealed record PlainPivotStep : MacroStep
{
    internal override void Play(Player p) => p.Editor.MakePivotPlain(p.Pivot(this));
}
