// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What belongs together on several sheets: the cells in the same place, or those with the same labels.</summary>
public enum GatherBy { Place, Labels }

/// <summary>The numbers of several sheets on one.</summary>
/// <param name="Sheets">The sheets they are taken from.</param>
/// <param name="By">What belongs together.</param>
/// <param name="Kind">Sum, average, count, largest or smallest.</param>
/// <param name="IsLive">With formulas that follow the sheets; otherwise the finished numbers.</param>
public sealed record GatherPlan(IReadOnlyList<Sheet> Sheets, GatherBy By, TotalKind Kind, bool IsLive)
{
    /// <summary>By labels: the head of the column with the names of the rows; null for the one most likely meant.</summary>
    public string? NamesFrom { get; init; }

    public static readonly TotalKind[] Kinds = [TotalKind.Sum, TotalKind.Average, TotalKind.Count, TotalKind.Max, TotalKind.Min];
}

/// <summary>Numbers added up one by one, so that the small ends of many amounts are not lost.</summary>
internal sealed class Tally
{
    private double _rest;

    public int Count { get; private set; }

    public double Sum { get; private set; }

    public double Min { get; private set; } = double.MaxValue;

    public double Max { get; private set; } = double.MinValue;

    /// <summary>One of the cells holds an error: then so does the result, as with a formula.</summary>
    public CellValue? Error { get; set; }

    public void Add(double number)
    {
        var y = number - _rest;
        var t = Sum + y;
        _rest = t - Sum - y;
        Sum = t;
        (Min, Max) = (Math.Min(Min, number), Math.Max(Max, number));
        Count++;
    }

    public CellValue Result(TotalKind kind) => Error is { } e && kind != TotalKind.Count ? e : kind switch
    {
        TotalKind.Average => Count == 0 ? CellValue.Empty : Sum / Count,
        TotalKind.Count => (double)Count,
        TotalKind.Max => Count == 0 ? CellValue.Empty : Max,
        TotalKind.Min => Count == 0 ? CellValue.Empty : Min,
        _ => Sum,
    };
}

/// <summary>A cell of what comes out: a label, or a result.</summary>
internal sealed record GatheredCell(CellValue Value, int Style, bool IsResult)
{
    /// <summary>The formula for it, given the address of the label of its row; null for one that is no result.</summary>
    public Func<string, string>? Formula { get; init; }

    /// <summary>It works on whole columns of cells at once.</summary>
    public bool IsArray { get; init; }
}

/// <summary>What gathering the numbers of several sheets gives, worked out before anything is written.</summary>
public sealed class Gathered
{
    internal Dictionary<CellPos, GatheredCell> Cells { get; } = [];

    /// <summary>The cells of the result: by place where they are on the sheets, otherwise from the first cell on.</summary>
    public Area Area { get; internal set; }

    public int Results { get; internal set; }

    /// <summary>The names of the sheets nothing could be taken from.</summary>
    public IReadOnlyList<string> LeftOut { get; internal set; } = [];

    /// <summary>The names of columns without numbers; they are left out when it goes by labels.</summary>
    public IReadOnlyList<string> WithoutNumbers { get; internal set; } = [];

    /// <summary>By labels: the column the names of the rows are taken from, and the others they could be taken from.</summary>
    public string? NamesFrom { get; internal set; }

    public IReadOnlyList<string> NameColumns { get; internal set; } = [];

    /// <summary>By place: so many rows and columns with numbers are called something else on some of the sheets. What does not belong together would be added up.</summary>
    public int Shifted { get; internal set; }

    /// <summary>An example of that.</summary>
    public string ShiftedExample { get; internal set; } = "";

    /// <summary>A text stands where there should be a number: on one sheet by place, in a column of numbers by labels.</summary>
    public int Mixed { get; internal set; }

    /// <summary>Numbers that were entered as texts do not count; the first of them.</summary>
    public int TextNumbers { get; internal set; }

    public string? TextNumberAt { get; internal set; }

    /// <summary>A day among the amounts, most likely a slip: it does not count.</summary>
    public string? DayAt { get; internal set; }

    /// <summary>By place: so many texts are others on some of the sheets, and are left empty. They name nothing.</summary>
    public int Emptied { get; internal set; }

    /// <summary>By labels: lists with numbers that are not the ones gathered, as "January: Costs (A6:B9)".</summary>
    public IReadOnlyList<string> OtherLists { get; internal set; } = [];

    /// <summary>By labels: sheets whose list has no names above its columns, so that only their order counts.</summary>
    public IReadOnlyList<string> WithoutHeads { get; internal set; } = [];

    /// <summary>The other lists can be gathered instead, by choosing another column with the names of the rows.</summary>
    public bool OthersCanBeChosen { get; internal set; }

    /// <summary>A number in the first row that may be a year above a column or an amount; it is taken for an amount.</summary>
    public string? YearAt { get; internal set; }

    /// <summary>By labels: the name of a row is an error; what is in that row does not count.</summary>
    public string? BadNameAt { get; internal set; }

    /// <summary>By labels: rows left out because their name says that they add others up.</summary>
    public IReadOnlyList<string> TotalRows { get; internal set; } = [];

    /// <summary>The first cell with an error.</summary>
    public string? ErrorAt { get; internal set; }

    /// <summary>There are percentages among the numbers added up.</summary>
    public bool HasPercents { get; internal set; }

    /// <summary>Running numbers and years are labels: they are not added up.</summary>
    public bool HasFixed { get; internal set; }

    /// <summary>With formulas everybody would have to wait after every change.</summary>
    internal bool IsSlow { get; set; }

    public bool IsEmpty => Results == 0;

    /// <summary>The first rows, to be looked at: the label, and the first results of the row.</summary>
    public IReadOnlyList<(string Label, IReadOnlyList<string> Results)> Sample { get; internal set; } = [];
}

public sealed partial class Editor
{
    /// <summary>More results than this are not written as formulas: each of them looks at every sheet.</summary>
    private const int MostLive = 30_000;

    private const int MostGathered = 500_000;

    /// <summary>Formulas that go through whole lists may look at so many cells altogether.</summary>
    private const long MostVisited = 5_000_000;

    private const int MostSheetsGathered = 250;

    /// <summary>A formula cannot be longer than 8,192 letters in Excel, in any language.</summary>
    private const int MostLetters = 7_500;

    /// <summary>A list may become so many rows longer, and formulas that cannot take whole columns still see them.</summary>
    private const int RowsToCome = 500;

    // ---- Which sheets, and how ----

    /// <summary>The sheets whose numbers can be gathered.</summary>
    public IReadOnlyList<Sheet> SheetsWithNumbers => [.. Book.Sheets.Where(s => s is { IsWorksheet: true, State: SheetState.Visible } && Book.Calculator.ValuesIn(s, s.UsedArea).Any(v => v.Value.IsNumber))];

    /// <summary>The sheets most likely meant: those that are alike, without one that sums up others already.</summary>
    public IReadOnlyList<Sheet> SheetsToGather()
    {
        var all = SheetsWithNumbers.Where(s => !SumsUpSheets(s)).ToList();
        if (all.Count < 3)
        {
            return all;
        }
        var labels = all.ToDictionary(s => s, s => Book.Calculator.ValuesIn(s, s.UsedArea).Take(20_000).Where(v => v.Value.IsText).Select(v => KeyOf(v.Value)).Where(k => k.Length > 0).ToHashSet());
        bool Alike(Sheet a, Sheet b)
        {
            var (x, y) = (labels[a], labels[b]);
            var both = x.Count(y.Contains);
            return x.Count + y.Count == 0 || both * 3 >= Math.Min(x.Count, y.Count) && both > 0;
        }
        var most = all.Select(s => all.Where(o => o == s || Alike(s, o)).ToList()).MaxBy(g => g.Count)!;
        return most.Count > 1 ? most : all;
    }

    /// <summary>Its formulas look at several other sheets: adding it to them would count everything twice.</summary>
    private bool SumsUpSheets(Sheet sheet)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var looked = 0;
        foreach (var (_, _, cell) in sheet.Cells.In(Area.Whole))
        {
            if (cell.Formula?.Tree is not { } tree || ++looked > 20_000)
            {
                continue;
            }
            Rewriter.Any(tree, n =>
            {
                if (n is AreaNode { Sheet: { Book: null } s } && !string.Equals(s.Name, sheet.Name, StringComparison.OrdinalIgnoreCase))
                {
                    seen.Add(s.Name);
                    if (s.Last is { } last)
                    {
                        seen.Add(last);
                    }
                }
                return false;
            });
            if (seen.Count > 1)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The better way for these sheets: by place when the same labels stand in the same cells, otherwise by the labels.</summary>
    public GatherBy WayToGather(IReadOnlyList<Sheet> sheets)
    {
        var fits = false;
        try
        {
            fits = Gather(new GatherPlan(sheets, GatherBy.Place, TotalKind.Sum, false)) is { Shifted: 0, IsEmpty: false };
        }
        catch (EditRefusedException)
        {
            // Too large for that; long lists with few names in them may still do.
        }
        return fits || sheets.Count(s => ListsWithLabels(s, null).Count > 0) < 2 ? GatherBy.Place : GatherBy.Labels;
    }

    // ---- Working it out ----

    /// <summary>What comes out; nothing is changed.</summary>
    public Gathered Gather(GatherPlan plan)
    {
        if (plan.Sheets.Count > MostSheetsGathered)
        {
            throw new EditRefusedException("refused.gatherSheets", MostSheetsGathered);
        }
        var result = plan.By == GatherBy.Place ? ByPlace(plan) : ByLabels(plan);
        if (plan.IsLive && (result.IsSlow || result.Results > MostLive))
        {
            throw new EditRefusedException("refused.gatherLive");
        }
        if (plan.IsLive && result.DayAt is { } day)
        {
            // A formula would have to pass over that cell, and would do so for ever: also when it has been put right.
            throw new EditRefusedException("refused.gatherDay", day);
        }
        var rows = result.Cells.Where(c => c.Value.IsResult).GroupBy(c => c.Key.Row).OrderBy(g => g.Key).Take(8).ToList();
        result.Sample = [.. rows.Select(g => (
            result.Cells.Where(c => c.Key.Row == g.Key && !c.Value.IsResult && !c.Value.Value.IsEmpty).OrderBy(c => c.Key.Col).Select(c => TextOf(c.Value)).FirstOrDefault() ?? "",
            (IReadOnlyList<string>)[.. g.OrderBy(c => c.Key.Col).Take(3).Select(c => TextOf(c.Value))]))];
        return result;

        string TextOf(GatheredCell c) => NumberFormat.For(Book.Styles[c.Style].Format).Format(c.Value, Book.Culture, Book.Date1904).Text.Trim();
    }

    private sealed class PlaceCell
    {
        public Tally? Numbers { get; set; }

        public CellValue Label { get; set; }

        public string LabelOn { get; set; } = "";

        public bool Differs { get; set; }

        public string Other { get; set; } = "";

        public int Style { get; set; }

        /// <summary>The number, when all sheets that have one here have the same; null when they do not.</summary>
        public double? Same { get; set; }

        /// <summary>The sheets with a day here, where others have an amount.</summary>
        public List<Sheet> Days { get; } = [];

        /// <summary>A number that was entered as a text.</summary>
        public string? TextNumberAt { get; set; }

        /// <summary>It is a number that stands above a column as its name: a year, for example.</summary>
        public bool IsHead { get; set; }
    }

    private Gathered ByPlace(GatherPlan plan)
    {
        var result = new Gathered();
        var cells = new Dictionary<CellPos, PlaceCell>();
        var empty = new List<string>();
        foreach (var sheet in plan.Sheets)
        {
            var any = false;
            var lists = ListsWithLabels(sheet, null);
            var heads = lists.Where(l => l.Place.Header).Select(l => l.Place.Area with { Row2 = l.Place.Area.Row1 }).ToList();
            result.YearAt ??= lists.Select(l => l.YearAt).FirstOrDefault(y => y is not null);
            foreach (var (row, col, v) in Book.Calculator.ValuesIn(sheet, sheet.UsedArea))
            {
                WorkGuard.Tick();
                if (v is { IsText: true, Text.Length: 0 })
                {
                    continue;
                }
                var at = new CellPos(row, col);
                var style = sheet.StyleAt(row, col);
                if (!cells.TryGetValue(at, out var cell))
                {
                    cells[at] = cell = new PlaceCell { Style = style };
                    if (cells.Count > MostGathered)
                    {
                        throw new EditRefusedException("refused.gatherLarge", MostGathered);
                    }
                }
                var isHead = v.IsNumber && heads.Exists(h => h.Contains(row, col));
                if (v.IsNumber && !isHead && !IsDay(style) || v.IsError)
                {
                    var first = cell.Numbers is null;
                    var numbers = cell.Numbers ??= new Tally();
                    if (v.IsError)
                    {
                        numbers.Error ??= v;
                        result.ErrorAt ??= Printer.SheetPrefix(new SheetSpec(sheet.Name)) + A1.Cell(row, col);
                        cell.Same = null;
                        continue;
                    }
                    any = true;
                    if (first && !cell.Label.IsEmpty)
                    {
                        cell.Style = style;
                    }
                    cell.Same = first || cell.Same == v.Number ? v.Number : null;
                    numbers.Add(v.Number);
                    result.HasPercents |= NumberFormat.For(Book.Styles[style].Format).IsPercent;
                }
                else
                {
                    if (isHead)
                    {
                        cell.IsHead = true;
                        result.HasFixed |= !IsDay(style);
                    }
                    else if (v.IsNumber)
                    {
                        cell.Days.Add(sheet);
                    }
                    else if (v.IsText && InputParser.TryNumber(v.Text, Book.Culture, Book.Date1904, out _))
                    {
                        cell.TextNumberAt ??= AddressOf(sheet, row, col);
                    }
                    if (cell.Label.IsEmpty)
                    {
                        (cell.Label, cell.LabelOn) = (v, sheet.Name);
                    }
                    else if (KeyOf(cell.Label) != KeyOf(v) && !cell.Differs)
                    {
                        (cell.Differs, cell.Other) = (true, sheet.Name + ": " + Shown(sheet, row, col).Trim());
                    }
                }
            }
            if (!any)
            {
                empty.Add(sheet.Name);
            }
        }
        result.LeftOut = empty;
        if (cells.Count == 0)
        {
            return result;
        }
        result.Area = new Area(cells.Keys.Min(k => k.Row), cells.Keys.Min(k => k.Col), cells.Keys.Max(k => k.Row), cells.Keys.Max(k => k.Col));
        var names = KeepCodes(cells, result);
        // Where the names of a row or column with numbers are not the same everywhere, what is added up may not belong together.
        var rows = cells.Where(c => c.Value.Numbers is not null).Select(c => c.Key.Row).ToHashSet();
        var cols = cells.Where(c => c.Value.Numbers is not null).GroupBy(c => c.Key.Col).ToDictionary(g => g.Key, g => g.Min(c => c.Key.Row));
        var filled = cells.Keys.GroupBy(k => k.Row).ToDictionary(g => g.Key, g => g.Count());
        var named = cells.Where(c => rows.Contains(c.Key.Row) && c.Value is { Numbers: null, Label.IsEmpty: false }).GroupBy(c => c.Key.Row).ToDictionary(g => g.Key, g => g.Any(c => c.Key.Col == names) ? names : g.Min(c => c.Key.Col));
        var top = cells.Keys.Min(k => k.Row);
        var isNamed = false;
        foreach (var (at, cell) in cells.OrderBy(c => c.Key.Row).ThenBy(c => c.Key.Col))
        {
            WorkGuard.Tick();
            if (cell.TextNumberAt is { } text && (cell.Numbers is not null || cell.Differs || at.Col != names && cols.TryGetValue(at.Col, out var begins) && (rows.Contains(at.Row) || at.Row > begins)))
            {
                result.TextNumbers++;
                result.TextNumberAt ??= text;
            }
            if (cell.Numbers is { } numbers)
            {
                result.Mixed += cell.Label is { IsEmpty: false, IsNumber: false } && cell.TextNumberAt is null ? 1 : 0;
                if (cell.Days.Count > 0)
                {
                    result.DayAt ??= AddressOf(cell.Days[0], at.Row, at.Col);
                }
                result.Cells[at] = new GatheredCell(numbers.Result(plan.Kind), cell.Style, true) { Formula = _ => OfPlace(plan, at) };
                result.Results++;
                continue;
            }
            // What stands left of the names is a code, and names the row as well.
            var isRow = rows.Contains(at.Row) && (at.Col <= names || named.GetValueOrDefault(at.Row, -1) == at.Col);
            var isColumn = !rows.Contains(at.Row) && cols.TryGetValue(at.Col, out var under) && at.Row < under && filled[at.Row] > 1;
            if (cell.Differs && (isRow || isColumn))
            {
                if (result.Shifted++ == 0)
                {
                    result.ShiftedExample = $"{at}: {cell.LabelOn}: {NumberFormat.For(Book.Styles[cell.Style].Format).Format(cell.Label, Book.Culture, Book.Date1904).Text.Trim()}; {cell.Other}";
                }
            }
            var label = cell.Differs ? CellValue.Empty : cell.Label;
            if (cell.Differs && !isNamed && !rows.Contains(at.Row) && !isColumn && at.Row <= top + 2 && cell.Label.IsText)
            {
                // The title says which month it is: here it is all of them.
                (isNamed, label) = (true, TitleOf(plan));
            }
            else if (cell.Differs && !isRow && !isColumn)
            {
                result.Emptied++;
            }
            result.Cells[at] = new GatheredCell(label, cell.Style, false);
        }
        return result;
    }

    private static string AddressOf(Sheet sheet, int row, int col) => Printer.SheetPrefix(new SheetSpec(sheet.Name)) + A1.Cell(row, col);

    private string TitleOf(GatherPlan plan) => (Hungarian ? "Összesítés: " : "Together: ") + plan.Sheets[0].Name + " – " + plan.Sheets[^1].Name;

    /// <summary>
    /// Running numbers and codes at the left of the names, and years side by side at the top, name what is there: nobody wants their sum.
    /// </summary>
    /// <returns>The column with the names of the rows; -1 when there is none.</returns>
    private int KeepCodes(Dictionary<CellPos, PlaceCell> cells, Gathered result)
    {
        foreach (var c in cells.Values.Where(c => c is { IsHead: true, Numbers.Count: > 0 }))
        {
            // What is the name of a column on one sheet is no amount on another.
            if (c.Same is null || !c.Label.Equals((CellValue)c.Same.Value))
            {
                (c.Differs, c.Other) = (true, $"{c.Numbers!.Min:0.####}");
            }
            c.Numbers = null;
        }
        void Fix(IEnumerable<KeyValuePair<CellPos, PlaceCell>> found)
        {
            foreach (var (at, c) in found)
            {
                if (c.Same is { } same)
                {
                    c.Label = same;
                }
                else
                {
                    (c.Label, c.Differs, c.LabelOn, c.Other) = (c.Numbers!.Min, true, "", $"{c.Numbers.Min:0.####} – {c.Numbers.Max:0.####}");
                }
                c.Numbers = null;
            }
            result.HasFixed = true;
        }
        var numbered = cells.Where(c => c.Value.Numbers is not null).Select(c => c.Key.Row).ToHashSet();
        var names = cells.Where(c => numbered.Contains(c.Key.Row) && c.Value is { Numbers: null, Label.IsText: true }).GroupBy(c => c.Key.Col).Where(g => g.Count() * 2 > numbered.Count).Select(g => g.Key).DefaultIfEmpty(-1).Min();
        foreach (var column in cells.Where(c => c.Key.Col < names && c.Value.Numbers is not null).GroupBy(c => c.Key.Col).ToList())
        {
            var down = column.OrderBy(c => c.Key.Row).ToList();
            var head = cells.Where(c => c.Key.Col == column.Key && c.Key.Row < down[0].Key.Row && c.Value.Label.IsText).OrderBy(c => c.Key.Row).Select(c => c.Value.Label.Text).LastOrDefault();
            if (IsCodeHead(head) || down.Count > 2 && down.Select((c, i) => c.Value.Same == i + 1).All(x => x))
            {
                Fix(down);
            }
        }
        var first = cells.Where(c => c.Value.Numbers is not null).Select(c => c.Key.Row).DefaultIfEmpty(-1).Min();
        var across = cells.Where(c => c.Key.Row == first && c.Value.Numbers is not null).OrderBy(c => c.Key.Col).ToList();
        if (across.Count > 1 && !across.Exists(c => cells.ContainsKey(new CellPos(first - 1, c.Key.Col))) && across.Select((c, i) => c.Value.Same is >= 1900 and <= 2200 && c.Value.Same == across[0].Value.Same + i).All(x => x) && across.TrueForAll(c => cells.ContainsKey(new CellPos(first + 1, c.Key.Col))))
        {
            Fix(across);
        }
        return names;
    }

    private static readonly string[] CodeWords = ["kód", "cikkszám", "azonosító", "sorszám", "code"], CodeHeads = ["ssz", "ssz.", "sz.", "id", "no", "no.", "nr", "nr.", "#"];

    /// <summary>What stands below it are codes, not amounts.</summary>
    private static bool IsCodeHead(string? head) => head is not null && (CodeHeads.Contains(head.Trim(), StringComparer.CurrentCultureIgnoreCase) || CodeWords.Any(w => head.Contains(w, StringComparison.CurrentCultureIgnoreCase)));

    private bool IsDay(int style) => NumberFormat.For(Book.Styles[style].Format) is { IsDate: true } f && f.Code.IndexOfAny(['y', 'Y', 'd', 'D']) >= 0;

    /// <summary>Every sheet is named by itself. January:March!B4 would be shorter, but it goes on meaning B4 when a row is put in on one of them, and the sum would be wrong without a word.</summary>
    private static string OfPlace(GatherPlan plan, CellPos at) =>
        Worked(plan.Kind, string.Join(',', plan.Sheets.Select(s => AddressOf(s, at.Row, at.Col))));

    /// <summary>The function over all of its cells. Without any number there is no average, largest or smallest one, and an error among them is seen.</summary>
    private static string Worked(TotalKind kind, string all)
    {
        var name = kind switch { TotalKind.Average => "AVERAGE", TotalKind.Count => "COUNT", TotalKind.Max => "MAX", TotalKind.Min => "MIN", _ => "SUM" };
        return kind is TotalKind.Sum or TotalKind.Count || all.Length > MostLetters / 3 ? $"{name}({all})" : $"IF(AND(COUNT({all})=0,ISNUMBER(SUM({all}))),\"\",{name}({all}))";
    }

    // ---- By the labels ----

    /// <summary>Texts are the same whatever the case of their letters and the spaces around them.</summary>
    private string KeyOf(CellValue v) => v.IsText ? NameOf(v.Text) is { Length: > 0 } text ? "t" + text.ToUpper(Book.Culture) : "" : v.IsNumber ? "n" + v.Number.ToString("R", CultureInfo.InvariantCulture) : v.IsBool ? v.Bool ? "b1" : "b0" : v.IsError ? "e" : "";

    /// <summary>A name without what nobody sees: spaces around it and doubled ones, those that do not break, and ends of lines. A formula has to be able to do the same (<see cref="Bare"/>).</summary>
    private static string NameOf(string text) => OneSpace(text.Replace((char)160, ' ').Replace('\n', ' ').Trim(' '));

    /// <summary>The same as a formula, for the names in some cells.</summary>
    private static string Bare(string cells, IEnumerable<string> written) => written.Any(w => w.Contains((char)160) || w.Contains('\n')) ? $"TRIM(SUBSTITUTE(SUBSTITUTE({cells},CHAR(160),\" \"),CHAR(10),\" \"))" : $"TRIM({cells})";

    /// <summary>A list whose rows have names in one column, and whose columns have names above them.</summary>
    private sealed record NamedList(ListPlace Place, int Names, IReadOnlyList<(int Col, string Key, CellValue Head)> Columns, IReadOnlyList<string> WithoutNumbers, bool HasTotals, HashSet<int> Skipped, IReadOnlyList<string> NameColumns)
    {
        public Sheet Sheet => Place.Sheet;

        /// <summary>The names of its rows, the first ones of a long list.</summary>
        public required HashSet<string> Rows { get; init; }

        /// <summary>One of the names is an error; a comparison with all of them would be one, too.</summary>
        public bool HasBadNames { get; init; }

        /// <summary>What the rows below it are called that add it up.</summary>
        public required HashSet<string> Totals { get; init; }

        /// <summary>A number in its first row that may be a year and is taken for an amount.</summary>
        public string? YearAt { get; init; }
    }

    /// <summary>The lists with numbers on a sheet that have names to go by.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="from">The head of the column with the names, when somebody has chosen it: lists without it are none.</param>
    private List<NamedList> ListsWithLabels(Sheet sheet, string? from)
    {
        const int Most = 40;
        var seen = new List<Area>();
        var found = new List<NamedList>();
        foreach (var (row, col, v) in Book.Calculator.ValuesIn(sheet, sheet.UsedArea))
        {
            WorkGuard.Tick();
            if (!v.IsNumber || seen.Exists(a => a.Contains(row, col)))
            {
                continue;
            }
            var list = ListAt(sheet, Area.Of(row, col));
            var around = Region(sheet, Area.Of(row, col));
            seen.Add(around.Union(list.Area));
            if (Named(list, around) is { } named)
            {
                found.Add(named);
            }
            if (seen.Count >= Most)
            {
                break;
            }
        }
        return found;

        NamedList? Named(ListPlace list, Area around)
        {
            // A line or two about the list may stand right above it, each in a single cell.
            for (var i = 0; i < 4 && !list.Header && list.Area is { Rows: > 2, Cols: > 1 } && Book.Calculator.ValuesIn(sheet, list.Area with { Row2 = list.Area.Row1 }).Take(2).Count() == 1; i++)
            {
                list = list with { Area = list.Area with { Row1 = list.Area.Row1 + 1 } };
                list = list with { Header = LooksLikeHeader(sheet, list.Area) };
            }
            if (!list.Header && IsHeadRow(list.Area))
            {
                list = list with { Header = true };
            }
            // Only now it is known where the list begins, and so which row adds all of it up.
            list = list with { Area = WithoutTotals(sheet, list.Area, list.Header) };
            if (!list.HasRows)
            {
                return null;
            }
            var words = Enumerable.Range(0, list.Area.Cols).Where(c => !HoldsNumbers(list, c) && Book.Calculator.ValuesIn(sheet, list.Column(c)).Any()).ToList();
            if (words.Count == 0 && list.Area.Cols > 1 && Book.Calculator.ValuesIn(sheet, list.Column(0)).ToList() is { Count: > 0 } edge
                && (edge.Exists(v => v.Value.IsText) || list.Header && IsCodeHead(sheet.ValueAt(list.Area.Row1, list.Area.Col1).Text) || edge.Count > 1 && list.Header && edge.TrueForAll(v => v.Value is { IsNumber: true, Number: >= 0 } && v.Value.Number == Math.Floor(v.Value.Number)) && edge.DistinctBy(v => v.Value.Number).Count() == edge.Count))
            {
                // Names may be numbers, most of them or all: codes of goods, for example.
                words.Add(0);
            }
            var names = NamesOf(list, words);
            if (names < 0)
            {
                return null;
            }
            // A total that was typed, or put together in another way, is known by its name.
            while (list.Data.Rows > 1 && IsTotal(sheet.ValueAt(list.Area.Row2, list.Area.Col1 + names)))
            {
                list = list with { Area = list.Area with { Row2 = list.Area.Row2 - 1 } };
            }
            var columns = new List<(int, string, CellValue)>();
            var without = new List<string>();
            for (var c = 0; c < list.Area.Cols; c++)
            {
                if (c == names)
                {
                    continue;
                }
                var isCounter = c < names && (IsRunningNumber(list, c) || list.Header && IsCodeHead(sheet.ValueAt(list.Area.Row1, list.Area.Col1 + c).Text));
                // Among days a number is no amount, but a day that is not shown as one.
                if (isCounter || HoldsDates(list, c) || !Book.Calculator.ValuesIn(sheet, list.Column(c)).Any(x => x.Value.IsNumber && !IsDay(sheet.StyleAt(x.Row, x.Col))))
                {
                    if (!isCounter && Book.Calculator.ValuesIn(sheet, list.Column(c)).Any())
                    {
                        without.Add(ColumnName(list, c));
                    }
                    continue;
                }
                var head = list.Header ? sheet.ValueAt(list.Area.Row1, list.Area.Col1 + c) : CellValue.Empty;
                columns.Add((c, KeyOf(head) is { Length: > 0 } key ? key : "#" + (c - names), head));
            }
            if (columns.Count == 0)
            {
                return null;
            }
            var table = Book.TableAt(sheet, list.Area.Row1, list.Area.Col1);
            var said = Book.Calculator.ValuesIn(sheet, list.Column(names)).ToList();
            HashSet<int> skipped = [.. SubtotalRows(list), .. said.Where(v => IsTotal(v.Value)).Select(v => v.Row)];
            var end = Math.Max(around.Row2, table?.TotalsRows > 0 ? table.Area.Row2 : 0);
            var nameCol = list.Area.Col1 + names;
            return new NamedList(list, names, columns, without, around.Row2 > list.Area.Row2 || table?.TotalsRows > 0, skipped, [.. words.Select(c => ColumnName(list, c))])
            {
                Rows = [.. said.Take(1000).Select(v => KeyOf(v.Value))],
                // Formulas look at the rows to come as well.
                HasBadNames = said.Exists(v => v.Value.IsError) || Book.Calculator.ValuesIn(sheet, new Area(list.Area.Row2, nameCol, Math.Min(A1.MaxRows - 1, list.Area.Row2 + RowsToCome), nameCol)).Any(v => v.Value.IsError),
                Totals = end <= list.Area.Row2 ? [] : [.. Book.Calculator.ValuesIn(sheet, new Area(list.Area.Row2 + 1, nameCol, end, nameCol)).Take(10).Select(v => KeyOf(v.Value)).Where(k => k.Length > 0)],
                YearAt = list.Header || !IsText(list.Area.TopLeft) || FirstRow(list.Area) is not { Count: > 0 } first || !first.TrueForAll(c => IsYear(c.Value) && !IsYear(sheet.ValueAt(c.Row + 1, c.Col))) ? null : AddressOf(sheet, first[0].Row, first[0].Col),
            };
        }

        static bool IsYear(CellValue v) => v is { IsNumber: true, Number: >= 1900 and <= 2200 } && v.Number == Math.Floor(v.Number);

        bool IsText(CellPos at) => sheet.ValueAt(at.Row, at.Col).IsText;

        // The numbers in the first row of a list that has others below it.
        List<(int Row, int Col, CellValue Value)> FirstRow(Area area) => area.Rows < 2 ? [] : [.. Book.Calculator.ValuesIn(sheet, area with { Row2 = area.Row1 }).Where(c => c.Value.IsNumber && !IsDay(sheet.StyleAt(c.Row, c.Col)))];

        // Bold or coloured, and the row below it is not.
        bool StandsOut(int row, int col)
        {
            CellStyle here = Book.Styles[sheet.StyleAt(row, col)], below = Book.Styles[sheet.StyleAt(row + 1, col)];
            return here.Bold && !below.Bold || here.Fill is not null && here.Fill != below.Fill;
        }

        // Words, days, years or the days of a month, with numbers below them.
        bool IsHeadRow(Area area)
        {
            var cells = area.Rows < 2 ? [] : Book.Calculator.ValuesIn(sheet, area with { Row2 = area.Row1 }).ToList();
            if (cells.Count < 2 || !cells[0].Value.IsText || cells.Exists(c => !c.Value.IsText && !c.Value.IsNumber))
            {
                return false;
            }
            var counted = FirstRow(area);
            var isSeries = counted.Select((c, i) => c.Value.Number == counted[0].Value.Number + i).All(x => x);
            // A single number that could be a year may as well be the rent: something else has to say that it is a heading.
            var areYears = counted.TrueForAll(c => IsYear(c.Value) && !IsYear(sheet.ValueAt(c.Row + 1, c.Col)))
                && (counted.Count > 1 || cells.Skip(1).Any(c => !counted.Exists(y => y.Col == c.Col) && sheet.ValueAt(c.Row + 1, c.Col).IsNumber) || cells.Exists(c => StandsOut(c.Row, c.Col)));
            var areHeads = counted.Count == 0 || isSeries && (areYears || counted.Count > 4 && counted[0].Value.Number == 1);
            return areHeads && cells.Skip(1).Any(o => Book.Calculator.ValuesIn(sheet, new Area(area.Row1 + 1, o.Col, area.Row2, o.Col)).Any(v => v.Value.IsNumber && !IsDay(sheet.StyleAt(v.Row, v.Col))));
        }

        // The first column with words. In a diary the days come first: there the kind of thing is meant that comes back, not the day.
        int NamesOf(ListPlace list, List<int> words)
        {
            if (from is not null)
            {
                return Enumerable.Range(0, list.Area.Cols).FirstOrDefault(c => KeyOf(ColumnName(list, c)) == KeyOf(from), -1);
            }
            var first = words.Count == 0 ? -1 : words[0];
            if (first < 0 || !HoldsDates(list, first) || words.FirstOrDefault(c => !HoldsDates(list, c), -1) is not (>= 0 and var other))
            {
                return first;
            }
            var said = Book.Calculator.ValuesIn(sheet, list.Column(other)).Take(1000).Select(v => KeyOf(v.Value)).ToList();
            return said.Distinct().Count() < said.Count ? other : first;
        }
    }

    /// <summary>"Total" and the like: the row adds up others.</summary>
    private static bool IsTotal(CellValue name) => name.IsText && Closing.Contains(NameOf(name.Text).TrimEnd(':', '.', ' '));

    /// <summary>
    /// The lists that belong together, one of each sheet. There may be several on a sheet, income and costs, for example, and the longest one need not be the same kind everywhere:
    /// the names of columns and rows tell which are alike.
    /// </summary>
    private (List<(Sheet Sheet, NamedList? List)> Chosen, List<NamedList> Others) ListsAlike(IReadOnlyList<Sheet> sheets, string? from)
    {
        var all = sheets.Select(s => (Sheet: s, Lists: ListsWithLabels(s, from))).ToList();
        static double Shared(ICollection<string> a, ICollection<string> b) => a.Count == 0 || b.Count == 0 ? 0 : a.Count(b.Contains) / (double)Math.Min(a.Count, b.Count);
        double Likeness(NamedList a, NamedList b) => (a.Place.Header && b.Place.Header && KeyOf(ColumnName(a.Place, a.Names)) == KeyOf(ColumnName(b.Place, b.Names)) ? 2 : 0)
            + Shared([.. a.Columns.Select(c => c.Key)], b.Columns.Select(c => c.Key).ToHashSet()) + Shared(a.Rows, b.Rows);
        // Every list of the first sheets is tried as the one that is meant.
        var model = all.Where(x => x.Lists.Count > 0).Take(4).SelectMany(x => x.Lists).Select(m => (List: m, Fits: all.Where(x => x.Lists.Count > 0).Select(x => x.Lists.Select(l => (Like: Likeness(m, l), Size: l.Place.Area.Count)).Max()).ToList()))
            .OrderByDescending(m => Math.Round(m.Fits.Sum(f => f.Like), 6)).ThenByDescending(m => m.Fits.Sum(f => f.Size)).Select(m => m.List).FirstOrDefault();
        var head = from is null && model is { Place.Header: true } ? ColumnName(model.Place, model.Names) : null;
        // What names the rows on that one names them everywhere, also where the columns stand in another order.
        var alike = head is null ? all : [.. all.Select(x => ListsWithLabels(x.Sheet, head) is { Count: > 0 } same ? (x.Sheet, same) : x)];
        var chosen = alike.Select(x => (x.Sheet, List: x.Lists.OrderByDescending(l => Likeness(model!, l)).ThenByDescending(l => l.Place.Area.Count).FirstOrDefault())).ToList();
        return (chosen, [.. all.SelectMany(x => x.Lists).Where(l => !chosen.Exists(c => c.Sheet == l.Sheet && c.List!.Place.Area == l.Place.Area))]);
    }

    /// <summary>A row or column of the result: what it is called, and how that is written on the sheets.</summary>
    private sealed class GatheredName(string key, CellValue value, int style)
    {
        public string Key { get; } = key;

        public CellValue Value { get; } = value;

        public int Style { get; } = style;

        /// <summary>The looks of its first number.</summary>
        public int? NumberStyle { get; set; }

        public HashSet<string> Written { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>Names in the order they come in: a new one is put after the one before it on its own sheet.</summary>
    private sealed class NamesInOrder
    {
        private readonly LinkedList<GatheredName> _all = [];
        private readonly Dictionary<string, LinkedListNode<GatheredName>> _byKey = [];
        private LinkedListNode<GatheredName>? _last;

        public IEnumerable<GatheredName> All => _all;

        public int Count => _all.Count;

        public void Begin() => _last = null;

        public GatheredName Take(string key, Func<GatheredName> make)
        {
            if (!_byKey.TryGetValue(key, out var node))
            {
                _byKey[key] = node = new LinkedListNode<GatheredName>(make());
                if (_last is null)
                {
                    if (_all.Count == 0)
                    {
                        _all.AddLast(node);
                    }
                    else
                    {
                        _all.AddFirst(node);
                    }
                }
                else
                {
                    _all.AddAfter(_last, node);
                }
            }
            _last = node;
            return node.Value;
        }
    }

    private Gathered ByLabels(GatherPlan plan)
    {
        var result = new Gathered();
        var (lists, others) = ListsAlike(plan.Sheets, plan.NamesFrom);
        result.LeftOut = [.. lists.Where(l => l.List is null).Select(l => l.Sheet.Name)];
        var all = lists.Select(l => l.List).OfType<NamedList>().ToList();
        if (all.Count == 0)
        {
            return result;
        }
        // A row that adds up the others on one sheet does so on the others, too, also where its number was only typed.
        var totals = all.SelectMany(l => l.Totals).ToHashSet();
        foreach (var list in totals.Count > 0 ? all : [])
        {
            for (var r = list.Place.Data.Row2; r > list.Place.Data.Row1 && totals.Contains(KeyOf(list.Sheet.ValueAt(r, list.Place.Area.Col1 + list.Names))); r--)
            {
                list.Skipped.Add(r);
            }
        }
        result.NamesFrom = ColumnName(all[0].Place, all[0].Names);
        result.YearAt = all.Select(l => l.YearAt).FirstOrDefault(y => y is not null);
        // The other lists can be gathered, too, one after the other: by the names of their rows. When a column was chosen, it is one of all there are.
        var toChoose = plan.NamesFrom is null ? [.. all, .. others] : plan.Sheets.SelectMany(s => ListsWithLabels(s, null)).ToList();
        result.NameColumns = [.. toChoose.SelectMany(l => l.NameColumns).DistinctBy(n => KeyOf(n))];
        var left = (plan.NamesFrom is null ? others : toChoose.Where(l => !all.Exists(a => a.Sheet == l.Sheet && a.Place.Area == l.Place.Area))).Where(l => l.Place.Header || l.Place.Area.Rows > 1).ToList();
        result.OthersCanBeChosen = left.Count > 0 && left.TrueForAll(l => KeyOf(ColumnName(l.Place, l.Names)) != KeyOf(result.NamesFrom));
        result.OtherLists = [.. left.Select(l => $"{l.Sheet.Name}: {ColumnName(l.Place, l.Names)} ({A1.Range(l.Place.Area)})")];
        result.WithoutHeads = [.. all.Where(l => !l.Place.Header && (l.Columns.Count > 1 || all.Exists(o => o.Place.Header))).Select(l => l.Sheet.Name)];
        result.WithoutNumbers = [.. all.SelectMany(l => l.WithoutNumbers).Distinct(StringComparer.CurrentCultureIgnoreCase)];
        result.TotalRows = [.. all.SelectMany(l => l.Skipped.Select(r => Shown(l.Sheet, r, l.Place.Area.Col1 + l.Names).Trim())).Where(n => n.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).Take(10)];
        var (rows, columns) = (new NamesInOrder(), new NamesInOrder());
        var numbers = new Dictionary<(string Row, string Col), Tally>();
        // Rows of a list that have the name of another one, but do not count: a formula has to pass over them.
        var holes = new Dictionary<(NamedList List, string Row, int Col), List<int>>();
        foreach (var list in all)
        {
            var (sheet, area, data) = (list.Sheet, list.Place.Area, list.Place.Data);
            columns.Begin();
            foreach (var (c, key, title) in list.Columns)
            {
                columns.Take(key, () => new GatheredName(key, title, list.Place.Header ? sheet.StyleAt(area.Row1, area.Col1 + c) : 0));
            }
            rows.Begin();
            for (var r = data.Row1; r <= data.Row2; r++)
            {
                WorkGuard.Tick();
                var name = sheet.ValueAt(r, area.Col1 + list.Names);
                if (name.IsError)
                {
                    result.BadNameAt ??= AddressOf(sheet, r, area.Col1 + list.Names);
                    continue;
                }
                var values = new List<(string Key, CellPos At, CellValue Value)>();
                foreach (var (c, key, _) in list.Columns)
                {
                    var (col, v) = (area.Col1 + c, sheet.ValueAt(r, area.Col1 + c));
                    if (v.IsEmpty || v is { IsText: true, Text.Length: 0 })
                    {
                        continue;
                    }
                    if (list.Skipped.Contains(r))
                    {
                        (holes.TryGetValue((list, KeyOf(name), c), out var rest) ? rest : holes[(list, KeyOf(name), c)] = []).Add(r);
                    }
                    else if (v.IsNumber && IsDay(sheet.StyleAt(r, col)))
                    {
                        result.DayAt ??= AddressOf(sheet, r, col);
                    }
                    else if (v.IsNumber || v.IsError)
                    {
                        values.Add((key, new CellPos(r, col), v));
                    }
                    else if (v.IsText && InputParser.TryNumber(v.Text, Book.Culture, Book.Date1904, out _))
                    {
                        result.TextNumbers++;
                        result.TextNumberAt ??= AddressOf(sheet, r, col);
                    }
                    else
                    {
                        result.Mixed++;
                    }
                }
                if (list.Skipped.Contains(r) || KeyOf(name).Length == 0 && values.Count == 0)
                {
                    continue;
                }
                var row = rows.Take(KeyOf(name), () => new GatheredName(KeyOf(name), name.IsText ? NameOf(name.Text) is { Length: > 0 } text ? text : CellValue.Empty : name, sheet.StyleAt(r, area.Col1 + list.Names)));
                row.Written.Add(name.IsText ? name.Text : "");
                foreach (var (key, at, v) in values)
                {
                    if (!numbers.TryGetValue((row.Key, key), out var tally))
                    {
                        numbers[(row.Key, key)] = tally = new Tally();
                    }
                    if (v.IsError)
                    {
                        tally.Error ??= v;
                        result.ErrorAt ??= Printer.SheetPrefix(new SheetSpec(sheet.Name)) + A1.Cell(at.Row, at.Col);
                        continue;
                    }
                    tally.Add(v.Number);
                    var style = sheet.StyleAt(at.Row, at.Col);
                    columns.Take(key, () => throw new InvalidOperationException()).NumberStyle ??= style;
                    result.HasPercents |= NumberFormat.For(Book.Styles[style].Format).IsPercent;
                }
                if ((long)rows.Count * columns.Count > MostGathered)
                {
                    throw new EditRefusedException("refused.gatherLarge", MostGathered);
                }
            }
        }
        var inOrder = rows.All.ToList();
        if (inOrder.Count > 1 && inOrder.TrueForAll(r => r.Value.IsNumber))
        {
            // Days have an order of their own.
            inOrder.Sort((a, b) => a.Value.Number.CompareTo(b.Value.Number));
        }
        // A row whose name is nowhere else in the column can be looked for in all of it, so that rows to come are seen, too.
        var elsewhere = all.ToDictionary(l => l, l => Book.Calculator.ValuesIn(l.Sheet, new Area(0, l.Place.Area.Col1 + l.Names, A1.MaxRows - 1, l.Place.Area.Col1 + l.Names)).Where(v => v.Row < l.Place.Data.Row1 || v.Row > l.Place.Data.Row2 || l.Skipped.Contains(v.Row)).Select(v => KeyOf(v.Value)).ToHashSet());
        var hasTotals = all.Exists(l => l.HasTotals) && plan.Kind is (TotalKind.Sum or TotalKind.Count);
        var head = columns.All.ToList();
        var names = all[0];
        var headStyle = names.Place.Header ? names.Sheet.StyleAt(names.Place.Area.Row1, names.Place.Area.Col1 + names.Names) : 0;
        result.Cells[default] = new GatheredCell(names.Place.Header ? names.Sheet.ValueAt(names.Place.Area.Row1, names.Place.Area.Col1 + names.Names) : CellValue.Empty, headStyle, false);
        for (var c = 0; c < head.Count; c++)
        {
            result.Cells[new CellPos(0, c + 1)] = new GatheredCell(head[c].Value, head[c].Style, false);
        }
        var numeric = inOrder.Exists(r => r.Value.IsText && InputParser.TryNumber(r.Value.Text, Book.Culture, Book.Date1904, out _));
        for (var r = 0; r < inOrder.Count; r++)
        {
            var row = inOrder[r];
            var isPlain = row.Value.IsNumber ? !numeric : row.Value.IsText && IsPlainName(row.Value.Text, row.Written);
            result.Cells[new CellPos(r + 1, 0)] = new GatheredCell(row.Value, row.Style, false);
            for (var c = 0; c < head.Count; c++)
            {
                WorkGuard.Tick();
                var column = head[c];
                var tally = numbers.GetValueOrDefault((row.Key, column.Key));
                if (tally is null && !(plan.IsLive && plan.Kind == TotalKind.Sum))
                {
                    continue;
                }
                var value = (tally ?? new Tally()).Result(plan.Kind);
                result.Cells[new CellPos(r + 1, c + 1)] = new GatheredCell(value, NumberStyleOf(plan.Kind, column.NumberStyle ?? 0), true)
                {
                    IsArray = plan.Kind is TotalKind.Max or TotalKind.Min || !isPlain,
                    Formula = label => OfLabels(plan.Kind, all, elsewhere, holes, row, column.Key, label, isPlain),
                };
                result.Results++;
            }
        }
        var last = inOrder.Count;
        if (hasTotals)
        {
            last++;
            var bold = new StyleChange { Bold = true, Top = new Edge(LineStyle.Thin, null) };
            result.Cells[new CellPos(last, 0)] = new GatheredCell(Hungarian ? "Összesen" : "Total", Book.Styles.With(0, bold), false);
            for (var c = 0; c < head.Count; c++)
            {
                var sum = new Tally();
                foreach (var row in inOrder)
                {
                    if (numbers.GetValueOrDefault((row.Key, head[c].Key)) is { } t && t.Result(plan.Kind) is var v)
                    {
                        if (v.IsError)
                        {
                            sum.Error ??= v;
                        }
                        else
                        {
                            sum.Add(v.Number);
                        }
                    }
                }
                var (from, to) = (new CellPos(1, c + 1), new CellPos(last - 1, c + 1));
                result.Cells[new CellPos(last, c + 1)] = new GatheredCell(sum.Result(TotalKind.Sum), Book.Styles.With(NumberStyleOf(plan.Kind, head[c].NumberStyle ?? 0), bold), true) { Formula = label => TotalUnder(label, from, to) };
            }
        }
        result.Area = new Area(0, 0, last, head.Count);
        result.IsSlow = result.Cells.Values.Count(c => c.IsArray) * all.Sum(l => (long)l.Place.Data.Rows) > MostVisited;
        return result;
    }

    /// <summary>The sum of the results above it. Where it stands is told by the address of the label of its row, "$A$9".</summary>
    private static string TotalUnder(string label, CellPos from, CellPos to)
    {
        A1.TryCell(label.Replace("$", "", StringComparison.Ordinal), out var row, out var col);
        // The label stands in column 0 and row "to.Row + 1" of the result.
        var (down, across) = (row - to.Row - 1, col);
        return $"SUM({A1.Range(new Area(from.Row + down, from.Col + across, to.Row + down, to.Col + across))})";
    }

    private int NumberStyleOf(TotalKind kind, int style) => kind == TotalKind.Count ? Book.Styles.With(style, new StyleChange { Format = "#,##0" }) : style;

    /// <summary>Whether a name can stand in a condition as it is.</summary>
    private bool IsPlainName(string text, IEnumerable<string> written) =>
        text.Length is > 0 and < 250 && text[0] is not ('=' or '<' or '>') && text.IndexOfAny(['*', '?', '~']) < 0 && written.All(w => w == NameOf(w)) && !InputParser.TryNumber(text, Book.Culture, Book.Date1904, out _)
        && !InputParser.Parse(text, Book.Culture, Book.Date1904).Value.IsBool && !InputParser.Parse(text, Book.Culture, Book.Date1904).Value.IsError;

    /// <summary>The formula of one result: what stands on each of the sheets in the row of that name and the column of that name.</summary>
    private string OfLabels(TotalKind kind, IReadOnlyList<NamedList> lists, Dictionary<NamedList, HashSet<string>> elsewhere, Dictionary<(NamedList List, string Row, int Col), List<int>> holes, GatheredName row, string column, string label, bool isPlain)
    {
        var (parts, counts) = (new List<string>(), new List<string>());
        // Conditions are quick in the longest lists; the others go through all rows for every result.
        var isConditional = isPlain && kind is (TotalKind.Sum or TotalKind.Count or TotalKind.Average);
        foreach (var list in lists)
        {
            var (sheet, place) = (list.Sheet, list.Place);
            var table = Book.Tables.FirstOrDefault(t => t.Sheet == sheet && t.HeaderRows > 0 && t.Area.Contains(place.Area));
            var isAlone = row.Key.Length > 0 && !elsewhere[list].Contains(row.Key);
            var prefix = Printer.SheetPrefix(new SheetSpec(sheet.Name));
            foreach (var (c, _, _) in list.Columns.Where(x => x.Key == column))
            {
                var gaps = holes.GetValueOrDefault((list, row.Key, c)) ?? [];
                foreach (var (first, last) in Pieces(place.Data, gaps))
                {
                    string Cells(int of)
                    {
                        // In a table of a single row its name means one cell, and what is said of single rows below would have to be known beforehand.
                        if (table is not null && isConditional && gaps.Count == 0 && list.Skipped.Count == 0)
                        {
                            var name = table.Columns[place.Area.Col1 + of - table.Area.Col1];
                            return Printer.Print(new TableNode(table.Name, TableItems.Data, name, name), FormulaSyntax.InFile, 0, 0);
                        }
                        var cells = place.Column(of);
                        return prefix + (isAlone && gaps.Count == 0 && isConditional ? $"${A1.Col(cells.Col1)}:${A1.Col(cells.Col1)}"
                            : A1.AbsRange(cells with { Row1 = first, Row2 = isAlone && last == place.Data.Row2 ? Math.Min(A1.MaxRows - 1, last + RowsToCome) : last }));
                    }
                    var (names, values) = (Cells(list.Names), Cells(c));
                    if (isConditional)
                    {
                        parts.Add($"SUMIF({names},{label},{values})");
                        // Every number is larger than that, and no text is.
                        counts.Add($"COUNTIFS({names},{label},{values},\">-1E+300\")");
                        continue;
                    }
                    // Compared letter by letter where a condition would take signs or spaces for something else.
                    var test = isPlain && row.Value.IsText ? $"{names}={label}" : row.Value.IsEmpty ? $"{Bare(names, row.Written)}=\"\"" : row.Value.IsText ? $"ISTEXT({names})*({Bare(names, row.Written)}={label})" : row.Value.IsNumber ? $"ISNUMBER({names})*({names}={label})" : $"{names}={label}";
                    test = list.HasBadNames ? $"IFERROR({test},FALSE)" : test;
                    if (first == last && !(isAlone && last == place.Data.Row2))
                    {
                        // Of a single row the comparison gives no list but a plain FALSE, and that counts as a number.
                        test = $"({test})*{{1;0}}";
                    }
                    // An empty cell is no nought, and an error is to be seen.
                    parts.Add(kind == TotalKind.Sum ? $"IF({test},{values})" : $"IF({test},IF({values}=\"\",\"\",{values}))");
                }
            }
        }
        var (sum, count) = (string.Join('+', parts), string.Join('+', counts));
        return parts.Count == 0 ? "0" : !isConditional ? Worked(kind, string.Join(',', parts))
            : kind == TotalKind.Sum ? sum : kind == TotalKind.Count ? count : $"IF(AND({count}=0,ISNUMBER({sum})),\"\",({sum})/({count}))";
    }

    /// <summary>What is left of the rows of a list without some of them.</summary>
    private static IEnumerable<(int First, int Last)> Pieces(Area data, IReadOnlyList<int> without)
    {
        var from = data.Row1;
        foreach (var r in without.Order().Append(data.Row2 + 1))
        {
            if (r > from)
            {
                yield return (from, r - 1);
            }
            from = r + 1;
        }
    }

    // ---- Writing it ----

    /// <summary>The cells the result would take when its first cell is this one.</summary>
    public static Area AreaFor(Gathered result, CellPos at) => result.Area.Move(at.Row - result.Area.Row1, at.Col - result.Area.Col1);

    /// <summary>How many cells there are filled already, those included that show a part of the result of another one.</summary>
    public long FilledIn(Sheet sheet, Area area) => sheet.Cells.In(area).LongCount(c => !c.Cell.IsBlank) + sheet.Spills.Keys.LongCount(k => area.Contains((int)(k >> 14), (int)(k & 16383)));

    /// <summary>
    /// Puts the numbers of several sheets onto a new one, or onto one that is there. The sheets they come from are only read.
    /// </summary>
    /// <param name="plan">Which sheets, and how.</param>
    /// <param name="name">What a new sheet is to be called.</param>
    /// <param name="to">The first cell on a sheet that is there; null for a new sheet.</param>
    /// <param name="overwrite">The user knows that something stands there, and wants it to go.</param>
    /// <returns>The sheet with the result.</returns>
    public Sheet Gather(GatherPlan plan, string name, (Sheet Sheet, CellPos At)? to = null, bool overwrite = false)
    {
        if (plan.Sheets.Count == 0)
        {
            throw new EditRefusedException("refused.gatherNothing");
        }
        var sheet = to?.Sheet ?? new Sheet(Book, FreeName(name)) { SheetId = NextSheetId, Changed = true };
        using var note = Note(plan.Sheets[0], [], () => new GatherStep([.. plan.Sheets.Select(s => s.Name)], plan.By, plan.Kind, plan.IsLive, name, sheet.Name) { ToAt = to?.At, Overwrite = overwrite ? true : null, NamesFrom = plan.NamesFrom });
        if (to is null)
        {
            CheckStructure();
        }
        else if (plan.Sheets.Contains(sheet))
        {
            // It would add itself up.
            throw new EditRefusedException("refused.gatherSource", sheet.Name);
        }
        var result = Gather(plan);
        if (result.IsEmpty)
        {
            throw new EditRefusedException(plan.By == GatherBy.Labels ? "refused.gatherNoLabels" : "refused.gatherNothing");
        }
        // Where the cells stand on the other sheets there they stand on the new one, too.
        var at = to?.At ?? result.Area.TopLeft;
        if (at.Row + (long)result.Area.Rows > A1.MaxRows || at.Col + (long)result.Area.Cols > A1.MaxCols)
        {
            throw new EditRefusedException("refused.pasteEdge");
        }
        var area = AreaFor(result, at);
        if (to is not null)
        {
            CheckCells(sheet, area);
            if (sheet.Merges.Any(m => m.Overlaps(area)))
            {
                throw new EditRefusedException("refused.gatherMerged", A1.Range(area));
            }
            if (Book.Tables.Any(t => t.Sheet == sheet && t.Area.Overlaps(area)))
            {
                throw new EditRefusedException("refused.gatherTable", A1.Range(area));
            }
            if (!overwrite && FilledIn(sheet, area) > 0)
            {
                throw new EditRefusedException("refused.gatherTaken", A1.Range(area));
            }
        }
        var first = plan.Sheets[0];
        var (down, across) = (at.Row - result.Area.Row1, at.Col - result.Area.Col1);
        Do("undo.gather", sheet, area, () =>
        {
            if (to is null)
            {
                Book.InsertSheet(plan.Sheets.Max(s => Book.Sheets.IndexOf(s)) + 1, sheet);
            }
            else
            {
                foreach (var (r, c, _) in sheet.Cells.In(area).ToList())
                {
                    Book.Put(sheet, r, c, null);
                }
                DropLinks(sheet, [area]);
            }
            if (plan.By == GatherBy.Place)
            {
                // Coloured cells without anything in them belong to the picture.
                foreach (var (r, c, cell) in first.Cells.In(result.Area).Where(x => x.Cell.IsBlank && x.Cell.Style != 0).ToList())
                {
                    Book.Put(sheet, r + down, c + across, new Cell(CellValue.Empty, null, cell.Style));
                }
            }
            foreach (var (pos, cell) in result.Cells.OrderBy(c => c.Key.Row).ThenBy(c => c.Key.Col))
            {
                WorkGuard.Tick();
                var (r, c) = (pos.Row + down, pos.Col + across);
                if (!cell.IsResult || !plan.IsLive)
                {
                    Book.Put(sheet, r, c, new Cell(cell.Value, null, LabelStyle(cell)));
                    continue;
                }
                var text = cell.Formula!("$" + A1.Col(at.Col) + (cell.IsArray ? "$" : "") + (r + 1).ToString(CultureInfo.InvariantCulture));
                if (text.Length > MostLetters)
                {
                    throw new EditRefusedException("refused.gatherLong");
                }
                Book.Put(sheet, r, c, new Cell(CellValue.Empty, cell.IsArray ? new Formula(Parser.Parse(text, FormulaSyntax.InFile, r, c), null, FormulaKind.Array, Area.Of(r, c)) : new Formula(Parser.Parse(text, FormulaSyntax.InFile, r, c), null), cell.Style));
            }
            if (to is null)
            {
                Dress(plan, result, first, sheet);
            }
        });
        return sheet;
    }

    /// <summary>A text that looks like a number has to stay a text.</summary>
    private int LabelStyle(GatheredCell cell) => cell.Value.IsText && !Book.Styles[cell.Style].QuotePrefix && !NumberFormat.For(Book.Styles[cell.Style].Format).IsText && NeedsQuote(cell.Value.Text) ? Book.Styles.With(cell.Style, new StyleChange { QuotePrefix = true }) : cell.Style;

    /// <summary>The new sheet looks like the ones it is made of.</summary>
    private void Dress(GatherPlan plan, Gathered result, Sheet first, Sheet sheet)
    {
        if (plan.By == GatherBy.Place)
        {
            var area = result.Area;
            foreach (var c in Enumerable.Range(area.Col1, area.Cols))
            {
                if (first.ColumnAt(c) is { Width: { } width, Hidden: false } like)
                {
                    // Sums are longer than what they are made of: only a width somebody has set stays as it is.
                    Book.PutColumns(sheet, c, c, x => x with { Width = width, CustomWidth = like.CustomWidth });
                }
            }
            var merges = first.Merges.Where(m => area.Contains(m) && result.Cells.Keys.Count(k => m.Contains(k.Row, k.Col)) <= 1).ToList();
            if (merges.Count > 0)
            {
                Book.SetMerges(sheet, merges);
            }
            for (var r = area.Row1; r <= area.Row2; r++)
            {
                if (first.Cells.Props(r) is { Height: { } height, CustomHeight: true, Hidden: false })
                {
                    Book.PutRow(sheet, r, sheet.Cells.Props(r) with { Height = height, CustomHeight = true });
                }
            }
            return;
        }
        var longest = result.Cells.Where(c => c.Key.Col == 0 && c.Value.Value.IsText).Select(c => c.Value.Value.Text.Length).DefaultIfEmpty(0).Max();
        Book.PutColumns(sheet, 0, 0, x => x with { Width = Math.Clamp(longest + 4, 14, 50) });
        for (var c = 1; c < result.Area.Cols; c++)
        {
            var words = result.Cells.GetValueOrDefault(new CellPos(0, c))?.Value is { IsText: true } head ? head.Text.Length : 0;
            Book.PutColumns(sheet, c, c, x => x with { Width = Math.Clamp(words + 3, 12, 30) });
        }
    }
}
