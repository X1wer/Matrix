// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Pivot tables as macros see them. Only a list of the same workbook can be their source: whatever would connect to something is missing here on purpose.</summary>
internal static partial class VbaClasses
{
    private static readonly (int Number, PivotFunction Function, string Hungarian, string English)[] PivotFunctions =
    [
        (-4157, PivotFunction.Sum, "Összeg", "Sum of"), (-4112, PivotFunction.Count, "Mennyiség", "Count of"), (-4106, PivotFunction.Average, "Átlag", "Average of"), (-4136, PivotFunction.Max, "Maximum", "Max of"), (-4139, PivotFunction.Min, "Minimum", "Min of"),
        (-4149, PivotFunction.Product, "Szorzat", "Product of"), (-4113, PivotFunction.CountNums, "Mennyiség", "Count of"), (-4155, PivotFunction.StdDev, "Szórás", "StdDev of"), (-4156, PivotFunction.StdDevp, "Szórásp", "StdDevp of"), (-4164, PivotFunction.Var, "Variancia", "Var of"),
        (-4165, PivotFunction.Varp, "Varp", "Varp of"),
    ];

    /// <summary>What Excel calls a result nobody has given a name.</summary>
    internal static string ValueName(VbaRunner r, PivotFunction f, string column) => PivotFunctions.First(x => x.Function == f) is var known && r.IsHungarian ? known.Hungarian + " / " + column : known.English + " " + column;

    private static PivotFunction FunctionOf(int number) => PivotFunctions.FirstOrDefault(f => f.Number == number) is { Number: not 0 } found ? found.Function : throw new VbaError(1004);

    private static VbaPivot P(VbaObject o) => o as VbaPivot ?? ((VbaPivotPart)o).Table;

    private static VbaPivotField Fd(VbaObject o) => (VbaPivotField)o;

    public static readonly VbaClass PivotCaches = new VbaClass("PivotCaches").With(
        Call("Create SourceType SourceData? Version?", (r, _, a) =>
        {
            if (r.Int(a[0]) != 1)
            {
                // 2 would be a database, 3 several lists, 4 another pivot table.
                throw VbaRunner.Unsupported("PivotCaches.Create SourceType");
            }
            var cells = a[1] as VbaRange ?? r.RangeNumbered(IsLeft(a[1]) ? throw new VbaError(1004) : r.Text(a[1]), r.Active);
            return new VbaPivotCache(cells.Areas.Count == 1 && cells.On == r.Book ? cells : throw new VbaError(1004), null);
        }, gives: "PivotCache"));

    public static readonly VbaClass PivotCache = new VbaClass("PivotCache").With(
        Call("CreatePivotTable TableDestination TableName? ReadData? DefaultVersion?", (r, o, a) => r.AddPivot((VbaPivotCache)o, a[0], IsLeft(a[1]) ? null : r.Text(a[1])), gives: "PivotTable"),
        Do("Refresh", (r, o, _) =>
        {
            if (((VbaPivotCache)o).Table is { } table)
            {
                r.RefreshPivot(table);
            }
        }),
        Usual("RefreshOnFileOpen", false, IsNo), Usual("MissingItemsLimit", VbaConstants.Automatic, (_, _) => true), Usual("SaveData", true, (r, v) => r.Convert.ToBool(v)));

    public static readonly VbaClass PivotTables = new VbaClass("PivotTables").With(
        Get("Count", (r, o) => r.PivotsOn(((VbaPart)o).Sheet).Count, VbaType.Long),
        Call("Item Index", (r, o, a) => r.PivotAt(((VbaPart)o).Sheet, a[0]), gives: "PivotTable"));

    private static VbaMember Fields(string name, string kind) => Get(name, (_, o) => new VbaPivotPart(PivotFields!, P(o), null, kind), gives: "PivotFields");

    private static VbaObject Cells(VbaRunner r, VbaObject o, Func<PivotTable, Area> area) => r.Cells(P(o).Sheet, area(r.TableOf(P(o))));

    /// <summary>The columns of the list a macro names, one or several.</summary>
    private static List<PivotBy>? Named(VbaRunner r, VbaPivot p, object? v)
    {
        if (IsLeft(v))
        {
            return null;
        }
        List<object?> all = r.Plain(v) is VbaArray list ? [.. Enumerable.Range(0, Math.Min(list.Data.Length, 1000)).Select(i => list.At(i))] : [v];
        return [.. all.Select(n => r.FieldNamed(p, r.Text(n), "")).Select(f => f is { Column: >= 0, Value: null } ? new PivotBy(f.Column) : throw VbaRunner.Unsupported("AddFields"))];
    }

    private static PivotPlan Without(PivotPlan plan, Func<PivotBy, bool> which) => plan with
    {
        Rows = [.. plan.Rows.Where(b => !which(b))], Columns = [.. plan.Columns.Where(b => !which(b))], Filters = [.. plan.Filters.Where(b => !which(b))],
    };

    private static VbaMember Total(string name, Func<PivotSetup, bool> get, Func<bool, PivotLook> put, Func<PivotLook, bool?> waiting) =>
        Property(name, (r, o) => P(o).IsWaiting ? waiting(P(o).Look) ?? true : get(r.TableOf(P(o)).Understand().Setup), (r, o, v) => r.Arrange(P(o), p => p, put(r.Convert.ToBool(v))), VbaType.Boolean);

    public static readonly VbaClass PivotTable = new VbaClass("PivotTable").With(
        Get("Name", (_, o) => P(o).IsGone ? throw new VbaError(1004) : P(o).Name, VbaType.String),
        Get("Parent", (_, o) => new VbaSheet(P(o).Sheet), gives: "Worksheet"),
        Get("PivotCache", (_, o) => new VbaPivotCache(null, P(o)), gives: "PivotCache"),
        Fields("PivotFields", ""), Fields("RowFields", "row"), Fields("ColumnFields", "column"), Fields("PageFields", "page"), Fields("DataFields", "data"),
        Get("DataPivotField", (_, o) => new VbaPivotPart(DataPivotField!, P(o)), gives: "?DataPivotField"),
        Get("CalculatedFields", (_, o) => new VbaPivotPart(CalculatedFields!, P(o)), gives: "?CalculatedFields"),
        Call("AddDataField Field Caption? Function?", (r, o, a) => AddValue(r, P(o), a[0] is VbaPivotField f ? f : r.FieldNamed(P(o), r.Text(a[0]), ""), IsLeft(a[1]) ? null : r.Text(a[1]), IsLeft(a[2]) ? null : r.Int(a[2])), gives: "PivotField"),
        Call("AddFields RowFields? ColumnFields? PageFields? AddToTable?", (r, o, a) =>
        {
            var p = P(o);
            var (rows, columns, pages, adds) = (Named(r, p, a[0]), Named(r, p, a[1]), Named(r, p, a[2]), OrNo(r, a[3]));
            r.Arrange(p, plan =>
            {
                var now = (rows ?? []).Concat(columns ?? []).Concat(pages ?? []).ToList();
                // What it had there makes room, unless it is told to stay.
                plan = adds ? Without(plan, b => now.Exists(n => n.Column == b.Column)) : plan with { Rows = rows is null ? [.. plan.Rows.Where(b => !now.Exists(n => n.Column == b.Column))] : [], Columns = columns is null ? [.. plan.Columns.Where(b => !now.Exists(n => n.Column == b.Column))] : [], Filters = pages is null ? [.. plan.Filters.Where(b => !now.Exists(n => n.Column == b.Column))] : [] };
                return plan with { Rows = [.. plan.Rows, .. rows ?? []], Columns = [.. plan.Columns, .. columns ?? []], Filters = [.. plan.Filters, .. pages ?? []] };
            });
            return true;
        }),
        Call("RefreshTable", (r, o, _) =>
        {
            r.RefreshPivot(P(o));
            return true;
        }, VbaType.Boolean),
        Do("Update", (r, o, _) => r.TableOf(P(o))),
        Do("ClearTable", (r, o, _) => r.Arrange(P(o), _ => new PivotPlan())),
        Do("ClearAllFilters", (r, o, _) => r.Arrange(P(o), p => p.KeepsFilters || p.Top is not null ? throw VbaRunner.Unsupported("ClearAllFilters") : p with { Hidden = new Dictionary<PivotBy, IReadOnlySet<string>>() })),
        Get("TableRange1", (r, o) => Cells(r, o, t => t.Body), gives: "Range"), Get("TableRange2", (r, o) => Cells(r, o, t => t.Full), gives: "Range"),
        Get("DataBodyRange", (r, o) => Cells(r, o, t => t.Understand().Layout is var l ? t.Body with { Row1 = t.Body.Row1 + l.HeadingRows, Col1 = t.Body.Col1 + l.LabelColumns } : t.Body), gives: "Range"),
        Get("RowRange", (r, o) => Cells(r, o, t => t.Understand() is var u && u.Setup.Rows.Count > 0 ? t.Body with { Row1 = t.Body.Row1 + u.Layout.HeadingRows - 1, Col2 = t.Body.Col1 + u.Layout.LabelColumns - 1 } : throw VbaRunner.Unsupported("RowRange")), gives: "Range"),
        Total("RowGrand", s => s.TotalColumn, v => new PivotLook { TotalColumn = v }, l => l.TotalColumn), Total("ColumnGrand", s => s.TotalRow, v => new PivotLook { TotalRow = v }, l => l.TotalRow),
        Do("RowAxisLayout RowLayout", (r, o, a) => r.Arrange(P(o), p => p, new PivotLook { Form = r.Int(a[0]) switch { 0 => (true, true), 1 => (false, false), 2 => (false, true), _ => throw new VbaError(1004) } })),
        Get("SourceData", (r, o) => r.SourceOf(P(o)) is { Table: { } list } ? list.Name : r.SourceOf(P(o)) is var s && r.IsHungarian ? $"{s.Sheet.Name}!S{s.Area.Row1 + 1}O{s.Area.Col1 + 1}:S{s.Area.Row2 + 1}O{s.Area.Col2 + 1}" : $"{s.Sheet.Name}!R{s.Area.Row1 + 1}C{s.Area.Col1 + 1}:R{s.Area.Row2 + 1}C{s.Area.Col2 + 1}", VbaType.String),
        // What Excel writes down each time a pivot table is recorded, though it says only what is usual.
        Usual("HasAutoFormat", true, (r, v) => r.Convert.ToBool(v)), Usual("DisplayErrorString", false, IsNo), Usual("DisplayNullString", true, (r, v) => r.Convert.ToBool(v)), Usual("EnableDrilldown", true, (_, _) => true), Usual("ErrorString", "", (r, v) => r.Convert.ToText(v).Length == 0),
        Usual("MergeLabels", false, IsNo), Usual("NullString", "", (r, v) => r.Convert.ToText(v).Length == 0), Usual("PageFieldOrder", 1, (r, v) => r.Convert.ToInt(v) is 1 or 2), Usual("PageFieldWrapCount", 0, (r, v) => r.Convert.ToInt(v) == 0), Usual("PreserveFormatting", true, (_, _) => true),
        Usual("SaveData", true, (r, v) => r.Convert.ToBool(v)), Usual("PrintTitles", false, IsNo), Usual("RepeatItemsOnEachPrintedPage", true, (_, _) => true), Usual("TotalsAnnotation", false, (_, _) => true), Usual("CompactRowIndent", 1, (_, _) => true), Usual("InGridDropZones", false, IsNo),
        Usual("DisplayFieldCaptions", true, (r, v) => r.Convert.ToBool(v)), Usual("DisplayMemberPropertyTooltips", false, (_, _) => true), Usual("DisplayContextTooltips", true, (_, _) => true), Usual("ShowDrillIndicators", true, (_, _) => true), Usual("PrintDrillIndicators", false, (_, _) => true),
        Usual("AllowMultipleFilters", false, IsNo), Usual("SortUsingCustomLists", true, (_, _) => true), Usual("FieldListSortAscending", false, (_, _) => true), Usual("ShowValuesRow", false, IsNo), Usual("CalculatedMembersInFilters", false, (_, _) => true), Usual("ManualUpdate", false, (_, _) => true),
        Do("RepeatAllLabels Repeat", (r, _, a) =>
        {
            // In the compact form there is nothing to repeat; in the others it would show.
            if (r.Int(a[0]) is not 1 and not 2)
            {
                throw new VbaError(1004);
            }
        }),
        Get("TableStyle2", (r, o) => (string?)r.TableOf(P(o)).Element("pivotTableStyleInfo")?.Attribute("name") ?? "", VbaType.String));

    // ---- Fields ----

    private static VbaPivotField AddValue(VbaRunner r, VbaPivot p, VbaPivotField f, string? caption, int? function)
    {
        if (f.Value is not null || !f.Of.IsSame(p))
        {
            throw new VbaError(1004);
        }
        var plan = r.PlanOf(p);
        var kind = function is { } n ? FunctionOf(n) : f.Column < 0 || IsOfNumbers(r, p, f.Column) ? PivotFunction.Sum : PivotFunction.Count;
        var names = r.ValueNames(p);
        // A column that is used once more is called like a second one: "Ár2".
        var usual = ValueName(r, kind, f.Own ?? r.SourceOf(p).Names[f.Column]) + (plan.Values.Any(v => v.Column == f.Column && v.Own == f.Own) ? "2" : "");
        var name = caption ?? usual;
        for (var i = 2; caption is null && names.Contains(name, StringComparer.OrdinalIgnoreCase); i++)
        {
            name = usual + "_" + VbaRunner.Whole(i);
        }
        if (name.Trim().Length is 0 or > 255 || names.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            throw new VbaError(1004);
        }
        r.Arrange(p, x => x with { Values = [.. x.Values, new PivotAsk(f.Column, kind) { Own = f.Own }] }, Looks(r, p, plan.Values.Count, (name, "General")));
        return new VbaPivotField(p, f.Column, plan.Values.Count) { Own = f.Own };
    }

    /// <summary>The names the results have by now, with one of them changed.</summary>
    private static PivotLook Looks(VbaRunner r, VbaPivot p, int at, (string? Name, string? Format) now, int? gone = null)
    {
        var all = new Dictionary<int, (string? Name, string? Format)>();
        foreach (var (i, name) in r.ValueNames(p).Index())
        {
            if (i != gone)
            {
                all[gone is { } g && i > g ? i - 1 : i] = (name, p.IsWaiting ? p.Look.Values.GetValueOrDefault(i).Format : null);
            }
        }
        if (gone is null)
        {
            all[at] = (now.Name ?? all.GetValueOrDefault(at).Name, now.Format ?? all.GetValueOrDefault(at).Format);
        }
        return new PivotLook { Values = all };
    }

    private static bool IsOfNumbers(VbaRunner r, VbaPivot p, int column)
    {
        var s = r.SourceOf(p);
        var cells = new Area(s.Area.Row1 + 1, s.Area.Col1 + column, s.Area.Row2, s.Area.Col1 + column);
        long n = 0;
        foreach (var (_, _, v) in s.Sheet.Book.Calculator.ValuesIn(s.Sheet, cells))
        {
            Formulas.WorkGuard.Tick();
            if (!v.IsNumber)
            {
                return false;
            }
            n++;
        }
        // One empty cell among them, and Excel counts instead of adding up.
        return n == cells.Rows;
    }

    /// <summary>1 down, 2 across, 3 above, 4 a result, 0 nowhere.</summary>
    private static int PlaceOf(VbaRunner r, VbaPivotField f) => f.Value is not null ? 4 : r.PlanOf(f.Of) is var p && p.Rows.Any(b => b.Column == f.Column) ? 1 : p.Columns.Any(b => b.Column == f.Column) ? 2 : p.Filters.Any(b => b.Column == f.Column) ? 3 : 0;

    private static void SetPlace(VbaRunner r, VbaPivotField f, int place)
    {
        if (place == 4)
        {
            if (f.Value is null)
            {
                f.Value = AddValue(r, f.Of, f, null, null).Value;
            }
            return;
        }
        if (f.Value is { } gone)
        {
            if (place != 0)
            {
                throw VbaRunner.Unsupported("DataFields.Orientation");
            }
            r.Arrange(f.Of, p => p with { Values = [.. p.Values.Where((_, i) => i != gone)] }, Looks(r, f.Of, 0, default, gone));
            f.Of.Moves.Add(i => i == gone ? null : i > gone ? i - 1 : i);
            f.Value = null;
            return;
        }
        if (f.Column < 0)
        {
            throw place == 0 ? VbaRunner.Unsupported("CalculatedField.Orientation") : new VbaError(1004);
        }
        r.Arrange(f.Of, p =>
        {
            var by = ByOf(p, f.Column);
            var hidden = p.Hidden.Where(h => h.Key.Column != f.Column || place != 0).ToDictionary(h => h.Key, h => h.Value);
            p = Without(p, b => b.Column == f.Column) with { Hidden = hidden };
            return place switch { 0 => p, 1 => p with { Rows = [.. p.Rows, by] }, 2 => p with { Columns = [.. p.Columns, by] }, 3 => p with { Filters = [.. p.Filters, by] }, _ => throw new VbaError(1004) };
        });
    }

    private static PivotBy ByOf(PivotPlan p, int column) => VbaRunner.ByOf(p, column);

    public static readonly VbaClass PivotFields = new VbaClass("PivotFields").With(
        Get("Count", (r, o) => r.FieldsOf(P(o), ((VbaPivotPart)o).Name).Count, VbaType.Long),
        Call("Item Index", (r, o, a) => r.FieldNamed(P(o), a[0], ((VbaPivotPart)o).Name), gives: "PivotField"));

    private static VbaMember Caption(string name) => Property(name, (r, o) => r.NameOf(Fd(o)), (r, o, v) =>
    {
        var (f, text) = (Fd(o), r.Convert.ToText(v));
        if (f.Value is not { } at)
        {
            throw text == r.NameOf(f) ? new VbaError(1004) : VbaRunner.Unsupported("PivotField." + name + " =");
        }
        if (text.Trim().Length is 0 or > 255 || r.SourceOf(f.Of).Names.Contains(text, StringComparer.OrdinalIgnoreCase))
        {
            throw new VbaError(1004);
        }
        r.Arrange(f.Of, p => p, Looks(r, f.Of, at, (text, null)));
    }, VbaType.String);

    public static readonly VbaClass PivotField = new VbaClass("PivotField").With(
        Caption("Name"), Caption("Caption"),
        Get("SourceName", (r, o) => Fd(o).Own ?? r.SourceOf(Fd(o).Of).Names[Fd(o).Column], VbaType.String),
        Property("Orientation", (r, o) => PlaceOf(r, Fd(o)), (r, o, v) => SetPlace(r, Fd(o), r.Convert.ToInt(v)), VbaType.Long),
        Property("Position", (r, o) =>
        {
            var (f, p) = (Fd(o), r.PlanOf(Fd(o).Of));
            return f.Value is { } at ? at + 1 : new[] { p.Rows, p.Columns, p.Filters }.Select(l => l.ToList().FindIndex(b => b.Column == f.Column)).Max() is >= 0 and var i ? i + 1 : throw new VbaError(1004);
        }, (r, o, v) =>
        {
            var (f, to) = (Fd(o), r.Convert.ToInt(v) - 1);
            var plan = r.PlanOf(f.Of);
            if (f.Value is { } at)
            {
                if (to < 0 || to >= plan.Values.Count)
                {
                    throw new VbaError(1004);
                }
                if (to != at)
                {
                    var order = Enumerable.Range(0, plan.Values.Count).Where(i => i != at).ToList();
                    order.Insert(to, at);
                    var names = r.ValueNames(f.Of);
                    r.Arrange(f.Of, p => p with { Values = [.. order.Select(i => p.Values[i])] }, new PivotLook { Values = order.Index().ToDictionary(x => x.Index, x => ((string?)names[x.Item], (string?)null)) });
                    f.Of.Moves.Add(i => order.IndexOf(i));
                    f.Value = to;
                }
                return;
            }
            IReadOnlyList<PivotBy> Moved(IReadOnlyList<PivotBy> all)
            {
                if (all.FirstOrDefault(b => b.Column == f.Column) is not { } by)
                {
                    return all;
                }
                if (to < 0 || to >= all.Count)
                {
                    throw new VbaError(1004);
                }
                var now = all.Where(b => b != by).ToList();
                now.Insert(to, by);
                return now;
            }
            if (!plan.Uses(f.Column))
            {
                throw new VbaError(1004);
            }
            var moved = plan with { Rows = Moved(plan.Rows), Columns = Moved(plan.Columns), Filters = Moved(plan.Filters) };
            if (!moved.Rows.SequenceEqual(plan.Rows) || !moved.Columns.SequenceEqual(plan.Columns) || !moved.Filters.SequenceEqual(plan.Filters))
            {
                r.Arrange(f.Of, _ => moved);
            }
        }, VbaType.Long),
        Property("Function", (r, o) => Fd(o).Value is { } at ? PivotFunctions.First(x => x.Function == r.PlanOf(Fd(o).Of).Values[at].Function).Number : throw new VbaError(1004), (r, o, v) =>
        {
            var (f, kind) = (Fd(o), FunctionOf(r.Convert.ToInt(v)));
            if (f.Value is not { } at)
            {
                throw new VbaError(1004);
            }
            var old = r.PlanOf(f.Of).Values[at];
            var column = f.Own ?? r.SourceOf(f.Of).Names[f.Column];
            // A name that only says what was worked out changes with it.
            var name = r.NameOf(f) == ValueName(r, old.Function, column) ? ValueName(r, kind, column) : null;
            var format = f.Of.IsWaiting ? null : r.TableOf(f.Of).Understand().Setup.Values[at].Format ?? "General";
            r.Arrange(f.Of, p => p with { Values = [.. p.Values.Select((x, i) => i == at ? x with { Function = kind } : x)] }, Looks(r, f.Of, at, (name, format)));
        }, VbaType.Long),
        Property("NumberFormat", (r, o) => Fd(o).Value is { } at ? r.TableOf(Fd(o).Of).Understand().Setup.Values[at].Format is { } code ? r.Formats.ToMacro(code) : "General" : throw VbaRunner.Unsupported("PivotField.NumberFormat"), (r, o, v) =>
        {
            var code = r.Convert.ToText(v) is { Length: > 0 and < 256 } text && FormatRules.FromMacro(text) is { } taken ? r.Formats.FromMacro(taken) : throw new VbaError(1004);
            r.Arrange(Fd(o).Of, p => p, Looks(r, Fd(o).Of, Fd(o).Value ?? throw VbaRunner.Unsupported("PivotField.NumberFormat"), (null, code)));
        }, VbaType.String),
        Get("PivotItems", (_, o) => new VbaPivotPart(PivotItems!, Fd(o).Of, Fd(o)), gives: "PivotItems"),
        Property("CurrentPage", (r, o) => PlaceOf(r, Fd(o)) != 3 ? throw new VbaError(1004) : r.ItemsOf(Fd(o)) is var all && all.Where(i => !i.Hidden).ToList() is var shown && shown.Count == 1 ? shown[0].Name : shown.Count == all.Count ? r.IsHungarian ? "(Mind)" : "(All)" : throw VbaRunner.Unsupported("CurrentPage"), (r, o, v) =>
        {
            var f = Fd(o);
            var all = PlaceOf(r, f) == 3 ? r.ItemsOf(f) : throw new VbaError(1004);
            var name = v is VbaPivotPart item ? item.Name : r.Text(v);
            if (name.ToUpperInvariant() is "(ALL)" or "(MIND)")
            {
                r.HideItems(f, new HashSet<string>());
                return;
            }
            var chosen = all.FirstOrDefault(i => i.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) ?? throw new VbaError(1004);
            r.HideItems(f, all.Where(i => i.Name != chosen.Name).Select(i => i.Name).ToHashSet());
        }),
        Do("ClearAllFilters", (r, o, _) => ClearFilters(r, Fd(o))), Do("ClearManualFilter", (r, o, _) => ClearFilters(r, Fd(o))),
        Do("AutoSort Order Field PivotLine? CustomSubtotal?", (r, o, a) =>
        {
            var (f, by) = (Fd(o), r.Text(a[1]));
            var order = r.Int(a[0]) switch { 1 => PivotOrder.Ascending, 2 => PivotOrder.Descending, -4135 => PivotOrder.Manual, _ => throw new VbaError(1004) };
            if (!IsLeft(a[2]) || !IsLeft(a[3]) || f.Column < 0 || PlaceOf(r, f) is not (1 or 2))
            {
                throw VbaRunner.Unsupported("AutoSort");
            }
            var value = r.ValueNames(f.Of).FindIndex(n => n.Equals(by, StringComparison.OrdinalIgnoreCase));
            if (value < 0 && !by.Equals(r.NameOf(f), StringComparison.OrdinalIgnoreCase))
            {
                throw new VbaError(1004);
            }
            r.Arrange(f.Of, p => p with { LargestFirst = false, KeepsOrder = true }, new PivotLook { Sorts = new Dictionary<PivotBy, (PivotOrder, int?)> { [ByOf(r.PlanOf(f.Of), f.Column)] = (order, value >= 0 ? value : null) } });
        }),
        // Only the first one, the usual total, and only whether there is one.
        Make("Subtotals Index?", (r, o, a) => IsLeft(a[0]) ? throw VbaRunner.Unsupported("Subtotals") : HasTotal(r, Fd(o), r.Int(a[0])), (r, o, a, v) =>
        {
            var f = Fd(o);
            if (IsLeft(a[0]) ? r.Plain(v) is not VbaArray { Data.Length: 12 } list || list.Data.Any(x => x is not false) : r.Int(a[0]) != 1)
            {
                throw VbaRunner.Unsupported("Subtotals");
            }
            var on = !IsLeft(a[0]) && r.Convert.ToBool(v);
            r.Arrange(f.Of, p =>
            {
                var totals = new Dictionary<PivotBy, IReadOnlyList<PivotFunction>>(p.Totals ?? new Dictionary<PivotBy, IReadOnlyList<PivotFunction>>());
                if (on)
                {
                    totals.Remove(ByOf(p, f.Column));
                }
                else
                {
                    totals[ByOf(p, f.Column)] = [];
                }
                return p with { Totals = totals };
            });
        }, VbaType.Variant, null)).Stands("Name");

    private static bool HasTotal(VbaRunner r, VbaPivotField f, int index)
    {
        var plan = r.PlanOf(f.Of);
        return index is < 1 or > 12 ? throw new VbaError(1004) : plan.Totals?.GetValueOrDefault(ByOf(plan, f.Column)) is not { } own ? index == 1 : index > 1 && own.Count > 0 ? throw VbaRunner.Unsupported("Subtotals") : false;
    }

    private static void ClearFilters(VbaRunner r, VbaPivotField f)
    {
        if (r.PlanOf(f.Of) is { KeepsFilters: true } or { Top: not null })
        {
            throw VbaRunner.Unsupported("ClearAllFilters");
        }
        r.HideItems(f, new HashSet<string>());
    }

    // ---- Items ----

    public static readonly VbaClass PivotItems = new VbaClass("PivotItems").With(
        Get("Count", (r, o) => r.ItemsOf(((VbaPivotPart)o).Field!).Count, VbaType.Long),
        Call("Item Index", (r, o, a) =>
        {
            var part = (VbaPivotPart)o;
            var all = r.ItemsOf(part.Field!);
            var found = r.Plain(a[0]) is string name ? all.FirstOrDefault(i => i.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) : r.Int(a[0]) is >= 1 and var n && n <= all.Count ? all[n - 1] : null;
            return new VbaPivotPart(PivotItem!, part.Table, part.Field, found?.Name ?? throw new VbaError(1004));
        }, gives: "PivotItem"));

    private static PivotChoice Item(VbaRunner r, VbaObject o) => r.ItemsOf(((VbaPivotPart)o).Field!).FirstOrDefault(i => i.Name == ((VbaPivotPart)o).Name) ?? throw new VbaError(1004);

    public static readonly VbaClass PivotItem = new VbaClass("PivotItem").With(
        Get("Name", (_, o) => ((VbaPivotPart)o).Name, VbaType.String), Get("Caption", (_, o) => ((VbaPivotPart)o).Name, VbaType.String), Get("Value", (_, o) => ((VbaPivotPart)o).Name, VbaType.String),
        Property("Visible", (r, o) => !Item(r, o).Hidden, (r, o, v) =>
        {
            var (part, shown) = ((VbaPivotPart)o, r.Convert.ToBool(v));
            if (Item(r, o).Hidden != shown)
            {
                return;
            }
            var hidden = r.ItemsOf(part.Field!).Where(i => i.Hidden).Select(i => i.Name).ToHashSet();
            if (shown ? !hidden.Remove(part.Name) : !hidden.Add(part.Name))
            {
                return;
            }
            if (hidden.Count >= r.ItemsOf(part.Field!).Count)
            {
                // Something has to be left, there as well.
                throw new VbaError(1004);
            }
            r.HideItems(part.Field!, hidden);
        }, VbaType.Boolean)).Stands("Name");

    /// <summary>The names of the results: beside each other (2) or below each other (1).</summary>
    public static readonly VbaClass DataPivotField = new VbaClass("DataPivotField").With(
        Property("Orientation", (r, o) => r.PlanOf(P(o)) is var p && p.Values.Count < 2 ? 0 : p.ValuesDown ? 1 : 2, (r, o, v) =>
        {
            var down = r.Convert.ToInt(v) switch { 1 => true, 2 => false, _ => throw new VbaError(1004) };
            if (r.PlanOf(P(o)).ValuesDown != down)
            {
                r.Arrange(P(o), p => p with { ValuesDown = down, ValuesAt = null });
            }
        }, VbaType.Long),
        Property("Position", (r, o) => r.PlanOf(P(o)) is var p ? (p.ValuesAt ?? (p.ValuesDown ? p.Rows : p.Columns).Count) + 1 : 1, (r, o, v) =>
        {
            var p = r.PlanOf(P(o));
            var count = (p.ValuesDown ? p.Rows : p.Columns).Count;
            var at = r.Convert.ToInt(v) - 1;
            if (at < 0 || at > count)
            {
                throw new VbaError(1004);
            }
            if ((p.ValuesAt ?? count) != at)
            {
                r.Arrange(P(o), x => x with { ValuesAt = at == count ? null : at });
            }
        }, VbaType.Long));

    public static readonly VbaClass CalculatedFields = new VbaClass("CalculatedFields").With(
        Get("Count", (r, o) => r.FieldsOf(P(o), "calculated").Count, VbaType.Long),
        Call("Add Name Formula UseStandardFormula?", (r, o, a) => throw VbaRunner.Unsupported("CalculatedFields.Add"), gives: "PivotField"));

    private static IEnumerable<VbaMember> OfPivots() => [Get("PivotTables", (_, o) => new VbaPart(PivotTables!, o), gives: "PivotTables")];

    private static VbaMember PivotOfCells() => OfCells("PivotTable", (r, c) => r.PivotsOn(c.Sheet).Find(p => p is { Part: not null, IsWaiting: false } && r.TableOf(p).Has(c.Area.Row1, c.Area.Col1)) ?? throw new VbaError(1004), gives: "PivotTable");
}
