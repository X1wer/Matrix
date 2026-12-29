// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Sheets.Vba.Run;

public sealed partial class VbaRunner
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private readonly List<StructureEdit> _edits = [];
    private readonly Dictionary<Sheet, (VbaRange Cells, VbaRange Active)> _selections = [];
    private Clip? _clip;
    // Copied cells are put in between only once; after they were pasted, no more. Measured with Excel.
    private bool _canBePutIn;
    private bool _hasDeleted;
    private FindOptions? _sought;
    // What Excel begins with: it looks at what was typed, and not at the results.
    private (bool InFormulas, bool ByColumns, bool Backwards) _how = (true, false, false);

    internal VbaDice Dice { get; } = new();

    // ---- Which cells ----

    /// <summary>How often rows, columns or cells were put in or taken out.</summary>
    internal int Edits => _edits.Count;

    /// <summary>Where areas are now.</summary>
    internal IReadOnlyList<Area> Moved(Sheet sheet, IReadOnlyList<Area> areas, ref int since)
    {
        for (; since < _edits.Count; since++)
        {
            var edit = _edits[since];
            if (edit.Sheet == sheet)
            {
                areas = [.. areas.Select(a => edit.Map(a)).OfType<Area>()];
            }
        }
        return areas.Count > 0 ? areas : throw new VbaError(424);
    }

    private void Restructure(StructureEdit edit, Action change)
    {
        change();
        _edits.Add(edit);
        Touch(edit.Sheet, Area.Of(edit.Span.Row1, edit.Span.Col1));
    }

    /// <summary>It is an error to use the cells of a sheet that was deleted.</summary>
    internal Sheet Alive(Sheet sheet) => !_hasDeleted || sheet.Book.Sheets.Contains(sheet) ? sheet : throw new VbaError(424);

    internal void DeleteSheet(Sheet sheet)
    {
        if (Book.Sheets.Count(s => s.State == SheetState.Visible && s != sheet) == 0)
        {
            throw new VbaError(1004);
        }
        var at = Book.Sheets.IndexOf(sheet);
        Editor.DeleteSheet(sheet);
        _hasDeleted = true;
        _clip = null;
        if (_hand.Active == sheet)
        {
            _hand.Active = Book.Sheets.Skip(at).Concat(Book.Sheets.Take(at).Reverse()).First(s => s.IsWorksheet && s.State == SheetState.Visible);
        }
        _hand.IsStale = true;
    }

    /// <summary>The sheet in front of the workbook that is worked with.</summary>
    internal Sheet Active
    {
        get => _hand.Active;
        set
        {
            if (value.State != SheetState.Visible)
            {
                throw new VbaError(1004);
            }
            _hand.Active = value;
        }
    }

    /// <summary>The sheet that is in front when it is over, and what is selected there.</summary>
    public Sheet LastSheet => LastSheetOf(_home);

    private static Sheet LastSheetOf(VbaBook b) => b.Book.Sheets is var all && all.Contains(b.Active) ? b.Active : all.Contains(b.First) ? b.First : all.First(s => s.IsWorksheet);

    /// <summary>The sheet that is in front of another workbook it has changed; null when it does not know it.</summary>
    public Sheet? LastSheetIn(Workbook other) => _books.Find(b => b.Book == other) is { } b ? LastSheetOf(b) : null;

    /// <summary>What is selected on that sheet; null when the macro has not selected anything there.</summary>
    public IReadOnlyList<Area>? LastSelection
    {
        get
        {
            try
            {
                return _selections.TryGetValue(LastSheet, out var s) ? s.Cells.Areas : null;
            }
            catch (VbaError)
            {
                // The selected cells are gone.
                return null;
            }
        }
    }

    /// <summary>The active cell on that sheet.</summary>
    public CellPos LastActive
    {
        get
        {
            try
            {
                return _selections.TryGetValue(LastSheet, out var s) ? s.Active.Area.TopLeft : default;
            }
            catch (VbaError)
            {
                return default;
            }
        }
    }

    internal (VbaRange Cells, VbaRange Active) SelectionOn(Sheet sheet)
    {
        if (_selections.TryGetValue(sheet, out var s))
        {
            try
            {
                _ = s.Cells.Areas;
                _ = s.Active.Areas;
                return s;
            }
            catch (VbaError)
            {
                // They were deleted.
            }
        }
        var at = new VbaRange(this, sheet, [Area.Of(sheet.ActiveCell.Row, sheet.ActiveCell.Col)]);
        return _selections[sheet] = (at, at);
    }

    internal void Select(VbaRange range, bool activate = false)
    {
        // Only in the workbook in front something can be selected.
        if (range.Sheet != _front.Active)
        {
            throw new VbaError(1004);
        }
        _picked.Remove(range.Sheet);
        var active = range.With(Area.Of(range.Area.Row1, range.Area.Col1));
        _selections[range.Sheet] = activate && SelectionOn(range.Sheet).Cells is var now && now.Areas.Any(a => a.Contains(range.Area.Row1, range.Area.Col1)) ? (now, active) : (range.With([.. range.Areas]), active);
    }

    internal VbaRange Cells(Sheet sheet, Area area, VbaBy by = VbaBy.Cells) => new(this, sheet, [area], by);

    /// <summary>The sheet of a module, by the name it has in the project of macros.</summary>
    private VbaSheet SheetOf(string module) => new(SheetNamed(_home.Book, module) ?? throw new VbaError(424));

    internal static Sheet? SheetNamed(Workbook book, string module) => book.Sheets.FirstOrDefault(s => s.IsWorksheet && string.Equals((string?)s.Element("sheetPr")?.Attribute("codeName"), module, StringComparison.OrdinalIgnoreCase));

    /// <summary>Cells by what they are called: "A1:B2,D4", the name of an area, a column of a table.</summary>
    internal VbaRange RangeOf(string text, Sheet sheet)
    {
        var plain = text.Contains('$', StringComparison.Ordinal) ? text.Replace("$", "", StringComparison.Ordinal) : text;
        if (A1.TryRange(plain, out var area))
        {
            return Cells(sheet, area);
        }
        if (plain.Contains(',', StringComparison.Ordinal) && !plain.Contains('[', StringComparison.Ordinal) && plain.Length <= 1000)
        {
            var parts = plain.Split(',', StringSplitOptions.TrimEntries);
            var areas = new List<Area>();
            foreach (var part in parts)
            {
                var one = A1.TryRange(part, out var a) ? [a] : RangeOf(part, sheet) is var other && other.Sheet == sheet ? other.Areas : throw new VbaError(1004);
                areas.AddRange(one);
            }
            return new VbaRange(this, sheet, areas);
        }
        if (text.Length is 0 or > 1000 || !Parser.TryParse(text, FormulaSyntax.English, 0, 0, out var tree) || tree is null || Rewriter.Any(tree, n => n is CallNode or InvokeNode))
        {
            throw new VbaError(1004);
        }
        if (MacroFence.Find(tree, Book, sheet, _ => false) is { } barrier)
        {
            throw new MacroRefusedException(barrier.Key, barrier.What, barrier.Inner ?? "");
        }
        Refresh();
        var eval = new Eval(Book, sheet, 0, 0);
        return eval.Run(tree, true).Ref is { } found && found.Areas.All(a => a.Sheet == found.Sheet) ? new VbaRange(this, found.Sheet, [.. found.Areas.Select(a => a.Area)]) : throw new VbaError(1004);
    }

    /// <summary>Range(…): one name, or two corners. Inside of other cells it counts from their first one.</summary>
    internal VbaRange RangeOf(object? first, object? second, Sheet sheet, VbaRange? within = null)
    {
        VbaRange One(object? x)
        {
            if (x is VbaRange r)
            {
                return r.Sheet == sheet ? r : throw new VbaError(1004);
            }
            var found = RangeOf(Text(x), sheet);
            return within is null || found.Sheet != sheet ? found : Shifted(found, within.Area.Row1, within.Area.Col1);
        }
        var a = One(first);
        if (second is VbaMissing)
        {
            return a;
        }
        var b = One(second);
        return a.Sheet == b.Sheet ? Cells(a.Sheet, Around(a).Union(Around(b))) : throw new VbaError(1004);

        static Area Around(VbaRange r) => r.Areas.Aggregate((x, y) => x.Union(y));
    }

    internal static Area Checked(long row1, long col1, long row2, long col2) =>
        row1 >= 0 && col1 >= 0 && row2 >= row1 && col2 >= col1 && row2 < A1.MaxRows && col2 < A1.MaxCols ? new Area((int)row1, (int)col1, (int)row2, (int)col2) : throw new VbaError(1004);

    internal static VbaRange Shifted(VbaRange r, long rows, long cols) => r.With([.. r.Areas.Select(a => Checked(a.Row1 + (a.IsWholeCols && rows == 0 ? 0 : rows), a.Col1 + cols, a.Row2 + rows, a.Col2 + cols))], r.By);

    /// <summary>One of the cells, rows or columns, counted from the first; it may lie behind the last one.</summary>
    internal VbaRange ItemOf(VbaRange r, object? row, object? col)
    {
        var a = r.Area;
        row = Plain(row);
        if (r.By == VbaBy.Rows)
        {
            var (first, last) = row is string s ? Lines(s, A1.TryRange(s + (s.Contains(':', StringComparison.Ordinal) ? "" : ":" + s), out var x) && x.IsWholeRows, x.Row1, x.Row2) : (Int(row) - 1, Int(row) - 1);
            var rows = r.With(Checked((long)a.Row1 + first, a.Col1, (long)a.Row1 + last, a.Col2), VbaBy.Rows);
            return col is VbaMissing ? rows : ItemOf(rows.With(rows.Area), 1, col);
        }
        if (r.By == VbaBy.Columns)
        {
            var (first, last) = row is string s ? Lines(s, A1.TryRange(s + (s.Contains(':', StringComparison.Ordinal) ? "" : ":" + s), out var x) && x.IsWholeCols, x.Col1, x.Col2) : (Int(row) - 1, Int(row) - 1);
            return col is VbaMissing ? r.With(Checked(a.Row1, (long)a.Col1 + first, a.Row2, (long)a.Col1 + last), VbaBy.Columns) : throw new VbaError(1004);
        }
        if (col is VbaMissing)
        {
            if (row is string)
            {
                throw new VbaError(13);
            }
            // By rows, one after the other.
            long n = Int(row) - 1L;
            return r.With(n >= 0 ? Checked(a.Row1 + n / a.Cols, a.Col1 + n % a.Cols, a.Row1 + n / a.Cols, a.Col1 + n % a.Cols) : throw new VbaError(1004));
        }
        long down = Int(row) - 1L;
        long across = Plain(col) is var c && c is string letters && !letters.All(char.IsAsciiDigit) ? A1.TryCell(letters + "1", out _, out var at) ? at : throw new VbaError(1004) : Int(c) - 1L;
        return r.With(Checked(a.Row1 + down, a.Col1 + across, a.Row1 + down, a.Col1 + across));

        static (int, int) Lines(string text, bool isGood, int first, int last) => isGood ? (first, last) : throw new VbaError(text.Length > 0 ? 1004 : 13);
    }

    private bool IsFilled(Sheet s, int row, int col) => s.Cells.Get(row, col) is { IsBlank: false } || s.HasSpills && !s.IsFreeAt(row, col);

    /// <summary>What Ctrl and an arrow come to. Hidden rows and columns are passed over.</summary>
    internal VbaRange EndOf(VbaRange r, int direction)
    {
        var (s, row, col) = (r.Sheet, r.Area.Row1, r.Area.Col1);
        if (_hand.IsUnsettled)
        {
            Refresh();
        }
        var (down, right) = direction switch { VbaConstants.Up or 3 => (-1, 0), VbaConstants.Down or 4 => (1, 0), VbaConstants.ToLeft or 1 => (0, -1), VbaConstants.ToRight or 2 => (0, 1), _ => throw new VbaError(1004) };
        var last = s.Cells.Last();
        if (s.HasSpills)
        {
            last = (Math.Max(last.Row, s.UsedArea.Row2), Math.Max(last.Col, s.UsedArea.Col2));
        }
        bool IsHidden(int rw, int cl) => down != 0 ? s.Cells.Props(rw).Hidden : s.ColumnAt(cl) is { Hidden: true };
        (int Row, int Col)? Next(int rw, int cl)
        {
            do
            {
                WorkGuard.Tick();
                (rw, cl) = (rw + down, cl + right);
            }
            while (rw >= 0 && cl >= 0 && rw < A1.MaxRows && cl < A1.MaxCols && IsHidden(rw, cl));
            return rw >= 0 && cl >= 0 && rw < A1.MaxRows && cl < A1.MaxCols ? (rw, cl) : null;
        }
        var now = (Row: row, Col: col);
        if (Next(row, col) is not { } next)
        {
            return r.With(Area.Of(row, col));
        }
        if (IsFilled(s, row, col) && IsFilled(s, next.Row, next.Col))
        {
            while (Next(now.Row, now.Col) is { } n && IsFilled(s, n.Row, n.Col))
            {
                now = n;
            }
            return r.With(Area.Of(now.Row, now.Col));
        }
        // From far below the last row right up to it.
        now = (down < 0 ? Math.Min(row, last.Row + 1) : row, right < 0 ? Math.Min(col, last.Col + 1) : col);
        now = (Math.Max(now.Row, 0), Math.Max(now.Col, 0));
        if (now != (row, col) && IsFilled(s, now.Row, now.Col))
        {
            return r.With(Area.Of(now.Row, now.Col));
        }
        while (Next(now.Row, now.Col) is { } n)
        {
            if (down > 0 && n.Row > last.Row || right > 0 && n.Col > last.Col)
            {
                return r.With(Area.Of(down > 0 ? A1.MaxRows - 1 : row, right > 0 ? A1.MaxCols - 1 : col));
            }
            now = n;
            if (IsFilled(s, n.Row, n.Col))
            {
                break;
            }
        }
        return r.With(Area.Of(now.Row, now.Col));
    }

    internal VbaObject Together(IEnumerable<VbaRange> all)
    {
        var areas = new List<Area>();
        VbaRange? first = null;
        foreach (var r in all)
        {
            if (first is null)
            {
                // Put together one by one, thousands of them: those that are there already are not looked at again.
                first = r;
                areas.AddRange(r.Areas);
                WorkGuard.Tick(1 + areas.Count / 16);
                continue;
            }
            if (r.Sheet != first.Sheet)
            {
                throw new VbaError(1004);
            }
            foreach (var a in r.Areas)
            {
                WorkGuard.Tick(1 + areas.Count / 2);
                // Beside the last one they become one area, as in Excel.
                if (areas.Count > 0 && areas[^1] is var last && (last.Col1 == a.Col1 && last.Col2 == a.Col2 && a.Row1 >= last.Row1 && a.Row1 <= last.Row2 + 1 || last.Row1 == a.Row1 && last.Row2 == a.Row2 && a.Col1 >= last.Col1 && a.Col1 <= last.Col2 + 1))
                {
                    areas[^1] = last.Union(a);
                }
                else if (areas.Exists(x => x.Contains(a)))
                {
                    continue;
                }
                else
                {
                    areas.Add(a);
                }
            }
        }
        return first is null ? VbaObject.Nothing : first.With(areas, first.By);
    }

    internal static VbaObject Common(IReadOnlyList<VbaRange> all)
    {
        var areas = all[0].Areas;
        foreach (var r in all.Skip(1))
        {
            if (r.Sheet != all[0].Sheet)
            {
                throw new VbaError(1004);
            }
            var found = new List<Area>();
            var with = r.Areas;
            foreach (var a in areas)
            {
                WorkGuard.Tick(1 + with.Count / 2);
                foreach (var b in with)
                {
                    if (a.Intersect(b) is { } both)
                    {
                        found.Add(both);
                    }
                }
                if (found.Count > VbaRange.MostAreas)
                {
                    throw new EditRefusedException("refused.tooMany");
                }
            }
            areas = found;
        }
        return areas.Count == 0 ? VbaObject.Nothing : all[0].With(areas);
    }

    // ---- Reading ----

    /// <summary>What is in a cell now. A plain value is there at once; for the result of a formula everything is brought up to date first.</summary>
    internal CellValue ValueAt(Sheet s, int row, int col)
    {
        WorkGuard.Tick();
        if (!_hand.IsUnsettled && !s.HasSpills && s.Cells.Get(row, col) is var cell && cell?.Formula is null)
        {
            return cell?.Constant ?? CellValue.Empty;
        }
        Refresh();
        return s.ValueAt(row, col);
    }

    private object? FromCell(Sheet s, int row, int col, bool dates)
    {
        var v = ValueAt(s, row, col);
        if (dates && v.IsNumber)
        {
            // How the cell looks decides what a macro gets: a day (but not a mere time), or money with four digits behind the decimal sign.
            var format = Book.Styles[s.StyleAt(row, col)].Format;
            if (NumberFormat.For(format).IsDay)
            {
                return new VbaDate(v.Number + (Book.Date1904 ? Serial.Offset1904 : 0));
            }
            if (Formats.IsMoney(format) && Math.Abs(v.Number) < 922_337_203_685_477)
            {
                return new VbaCurrency(Math.Round((decimal)v.Number, 4));
            }
        }
        return FromCell(v);
    }

    internal static object? FromCell(CellValue v) => v.Kind switch
    {
        ValueKind.Number => v.Number,
        ValueKind.Text => v.Text,
        ValueKind.Bool => v.Bool,
        ValueKind.Error => VbaErrorValue.Of(v.Error),
        _ => null,
    };

    /// <summary>The value of one cell, or an array of them.</summary>
    internal object? Read(VbaRange r, Func<Sheet, int, int, object?> one)
    {
        var a = r.Area;
        if (a.IsSingle)
        {
            return one(r.Sheet, a.Row1, a.Col1);
        }
        if (a.Count > VbaArray.Most)
        {
            throw new VbaError(7);
        }
        var all = new VbaArray(VbaType.Variant, [(1, a.Rows), (1, a.Cols)]);
        // What nothing was put into stays empty by itself.
        if (a.Intersect(UsedArea(r.Sheet)) is { } u)
        {
            for (var col = u.Col1; col <= u.Col2; col++)
            {
                for (var row = u.Row1; row <= u.Row2; row++)
                {
                    all.Data[(col - a.Col1) * a.Rows + (row - a.Row1)] = one(r.Sheet, row, col);
                }
            }
        }
        return all;
    }

    internal object? Value(VbaRange r) => Read(r, (s, row, col) => FromCell(s, row, col, true));

    internal object? Value2(VbaRange r) => Read(r, (s, row, col) => FromCell(s, row, col, false));

    internal object? Formula(Sheet s, int row, int col) => WrittenAs(s, row, col, FormulaSyntax.English, CultureInfo.InvariantCulture);

    internal object? FormulaLocal(Sheet s, int row, int col) => WrittenAs(s, row, col, Editor.Syntax, Book.Culture);

    private string WrittenAs(Sheet s, int row, int col, FormulaSyntax syntax, CultureInfo culture)
    {
        WorkGuard.Tick();
        // Hidden from macros as well, even from those the protection lets through.
        if (s.IsProtected && s.Cells.Get(row, col) is { Formula: not null } hidden && Book.Styles[hidden.Style].HidesFormula)
        {
            throw new VbaError(1004);
        }
        return s.Cells.Get(row, col) is not { } cell ? "" : cell.Formula is { } f ? f.Display(row, col, syntax) : cell.Constant.Kind switch
        {
            ValueKind.Number => NumberFormat.General(cell.Constant.Number, culture),
            ValueKind.Text => cell.Constant.Text,
            ValueKind.Bool => cell.Constant.Bool ? "TRUE" : "FALSE",
            ValueKind.Error => Errors.Name(cell.Constant.Error),
            _ => "",
        };
    }

    internal Area UsedArea(Sheet s)
    {
        if (_hand.IsStale)
        {
            Refresh();
        }
        return s.UsedArea;
    }

    /// <summary>From the first cell with something in it to the last one.</summary>
    internal Area FilledArea(Sheet s)
    {
        var used = UsedArea(s);
        int row = int.MaxValue, col = int.MaxValue;
        foreach (var (r, data) in s.Cells.Rows())
        {
            if (data.Count > 0)
            {
                row = Math.Min(row, r);
                col = Math.Min(col, data.ColAt(0));
            }
        }
        return row == int.MaxValue ? used : used with { Row1 = row, Col1 = col };
    }

    internal string Shown(Sheet s, int row, int col)
    {
        // Between the thousands Excel gives macros an ordinary blank.
        return ValueAt(s, row, col).IsNumber ? Editor.Shown(s, row, col).Replace((char)0xA0, ' ').Replace((char)0x202F, ' ') : Editor.Shown(s, row, col);
    }

    // ---- Writing ----

    /// <summary>What a value is in a cell. Texts are read as if they had been typed in English, as Excel reads those of its macros.</summary>
    private (CellValue Value, string? Format) ToCell(object? value)
    {
        switch (value)
        {
            case null or VbaNull:
                return (CellValue.Empty, null);
            case VbaMissing:
                return (ErrorCode.NA, null);
            case bool b:
                return (b, null);
            case VbaErrorValue e:
                return (e.Code, null);
            case VbaDate d:
                return d.Days < (Book.Date1904 ? Serial.Offset1904 : 0) ? throw new VbaError(1004)
                    : (CellValue.Of(d.Days - (Book.Date1904 ? Serial.Offset1904 : 0)), Math.Floor(d.Days) == d.Days && d.Days != 0 ? BuiltInFormats.ShortDate : d.Days < 1 ? "h:mm:ss AM/PM" : BuiltInFormats.ShortDateTime);
            case VbaCurrency c:
                // Money has two digits in a cell, whatever it had before.
                return (CellValue.Of((double)Math.Round(c.Amount, 2, MidpointRounding.AwayFromZero)), Formats.Money);
            case string s:
                if (s.Length > FunctionTable.MaxText)
                {
                    throw new VbaError(1004);
                }
                var parsed = Formats.Parse(s, Book.Date1904, Book.Now());
                return (parsed.Value, parsed.Format);
            default:
                return (CellValue.Of(Convert.ToDouble(value)), null);
        }
    }

    /// <summary>What has to be made is counted over all the pieces: each of them may be small enough, and all of them together too much.</summary>
    private static void Allow(VbaRange r, long most)
    {
        long n = 0;
        foreach (var a in r.Areas)
        {
            n += a.Count;
        }
        if (n > most)
        {
            throw new EditRefusedException("refused.tooMany");
        }
    }

    /// <summary>The number a text gives when it is typed in English: "1.5", "50%", "1/15/2024"; "2024.01.15" is a text.</summary>
    private double? InEnglish(string text) => Formats.Parse(text, Book.Date1904, Book.Now()).Value is { IsNumber: true } v ? v.Number : null;

    private static bool IsFormulaText(object? value) => value is string { Length: > 1 } s && s[0] == '=';

    /// <summary>Puts a value, or a table of values, into cells.</summary>
    internal void Write(VbaRange range, object? value, VbaWay way = VbaWay.English)
    {
        Put(range, value, way);
        Changed(range.Sheet, range.Areas);
    }

    private void Put(VbaRange range, object? value, VbaWay way)
    {
        var s = range.Sheet;
        Allow(range, 2_000_000);
        // Of several cells only those are written that a filter does not hide: it is like this in Excel, though hardly anybody knows.
        var areas = range.Areas is [{ IsSingle: true }] ? range.Areas : Editing.Editor.WithoutFiltered(s, range.Areas);
        if (value is not VbaArray array)
        {
            if (IsFormulaText(value))
            {
                WriteFormula(s, areas, (string)value!, way);
                return;
            }
            var (one, format) = way == VbaWay.Local && value is string typed && InputParser.Parse(typed, Book.Culture, Book.Date1904, Book.Now()) is var parsed ? (parsed.Value, parsed.Format) : ToCell(value);
            foreach (var a in areas)
            {
                Editor.SetValues(s, a, (r, c) => value is string text && !text.StartsWith('\'') && TakesTexts(s, a.Row1 + r, a.Col1 + c) ? text : one, (_, _) => format, accept: true);
                Touch(s, a);
            }
            return;
        }
        if (array.Bounds.Length is 0 or > 2)
        {
            throw new VbaError(array.Bounds.Length == 0 ? 13 : 1004);
        }
        var (rows, cols) = array.Bounds.Length == 1 ? (1, array.Data.Length) : (array.Bounds[0].High - array.Bounds[0].Low + 1, array.Bounds[1].High - array.Bounds[1].Low + 1);
        if (array.Data.Length == 0)
        {
            throw new VbaError(1004);
        }
        foreach (var a in areas)
        {
            WorkGuard.Need(a.Count * 40);
            // One row or one column repeats; what lies outside is not available.
            object? At(int r, int c) => (rows == 1 ? 0 : r) is var y && (cols == 1 ? 0 : c) is var x && y < rows && x < cols ? array.At(x * rows + y) : VbaMissing.Value;
            var cells = new (CellValue Value, string? Format)[a.Count];
            var formulas = new List<(int Row, int Col, string Text)>();
            for (var r = 0; r < a.Rows; r++)
            {
                for (var c = 0; c < a.Cols; c++)
                {
                    WorkGuard.Tick(4);
                    var v = At(r, c) is VbaObject thing ? Plain(thing) : At(r, c);
                    if (v is VbaArray)
                    {
                        throw new VbaError(1004);
                    }
                    if (IsFormulaText(v))
                    {
                        formulas.Add((a.Row1 + r, a.Col1 + c, (string)v!));
                    }
                    else
                    {
                        cells[(long)r * a.Cols + c] = v is string text && !text.StartsWith('\'') && TakesTexts(s, a.Row1 + r, a.Col1 + c) ? (text, null) : ToCell(v);
                    }
                }
            }
            Editor.SetValues(s, a, (r, c) => cells[(long)r * a.Cols + c].Value, (r, c) => cells[(long)r * a.Cols + c].Format, accept: true);
            Touch(s, a);
            foreach (var (row, col, text) in formulas)
            {
                WriteFormula(s, [Area.Of(row, col)], text, way);
            }
        }
    }

    private bool TakesTexts(Sheet s, int row, int col) => NumberFormat.For(Book.Styles[s.StyleAt(row, col)].Format).IsText;

    /// <summary>One formula for all the cells; what it refers to moves along with them.</summary>
    private void WriteFormula(Sheet s, IReadOnlyList<Area> areas, string text, VbaWay way)
    {
        var (row, col) = (areas[0].Row1, areas[0].Col1);
        if (TakesTexts(s, row, col))
        {
            // In a cell for texts it is one.
            foreach (var a in areas)
            {
                Editor.SetValues(s, a, (_, _) => text, null, accept: true);
                Touch(s, a);
            }
            return;
        }
        var tree = VbaFormulas.Read(text, way, Book, row, col) ?? throw new VbaError(1004);
        if (MacroFence.Find(tree, Book, s, _ => false) is { } barrier)
        {
            throw new MacroRefusedException(barrier.Key, barrier.What, barrier.Inner ?? "");
        }
        try
        {
            Editor.SetInputs(s, areas, areas[0].TopLeft, "=" + Printer.Print(tree, Editor.Syntax, row, col), accept: true);
        }
        catch (FormulaException)
        {
            throw new VbaError(1004);
        }
        foreach (var a in areas)
        {
            Touch(s, a);
        }
        _hand.IsUnsettled = true;
    }

    // ---- Looks ----

    /// <summary>The styles there are in some cells, each once.</summary>
    internal HashSet<int> StylesIn(VbaRange r)
    {
        var found = new HashSet<int>();
        foreach (var a in r.Areas)
        {
            var s = r.Sheet;
            if (a.Count <= 20_000)
            {
                WorkGuard.Tick((int)a.Count);
                for (var row = a.Row1; row <= a.Row2; row++)
                {
                    for (var col = a.Col1; col <= a.Col2; col++)
                    {
                        found.Add(s.StyleAt(row, col));
                    }
                }
                continue;
            }
            foreach (var (_, _, cell) in s.Cells.In(a))
            {
                WorkGuard.Tick();
                found.Add(cell.Style);
            }
            for (var col = a.Col1; col <= a.Col2; col++)
            {
                // A row nobody has touched shows what the columns look like.
                found.Add(s.ColumnAt(col)?.Style ?? 0);
            }
        }
        return found;
    }

    /// <summary>What the cells have in common; Null when they differ.</summary>
    internal object? Look(VbaRange r, Func<CellStyle, object?> of)
    {
        object? first = null;
        var isFirst = true;
        foreach (var style in StylesIn(r))
        {
            var value = of(Book.Styles[style]);
            if (!isFirst && !Equals(value, first))
            {
                return VbaNull.Value;
            }
            (first, isFirst) = (value, false);
        }
        return first;
    }

    /// <summary>The same for what is about letters: in a cell they need not all look alike.</summary>
    internal object? LookOfLetters(VbaRange r, Func<CellStyle, object?> of)
    {
        var all = Look(r, of);
        foreach (var a in all is VbaNull ? [] : r.Areas)
        {
            foreach (var (_, _, cell) in r.Sheet.Cells.In(a))
            {
                WorkGuard.Tick();
                if (cell.Extra?.Rich is not null && RichText.Of(Book.Styles, cell) is { } rich && rich.Parts(Book.Styles[cell.Style]).Any(p => !Equals(of(p.Look), all)))
                {
                    return VbaNull.Value;
                }
            }
        }
        return all;
    }

    internal void CalculateNow()
    {
        ForgetClip();
        Refresh();
    }

    /// <summary>Another look; when more than the colours changes, copying is over.</summary>
    internal void ForgetClip(StyleChange change)
    {
        if (change with { Color = null, Fill = null } != new StyleChange())
        {
            ForgetClip();
        }
    }

    internal void Dress(VbaRange r, StyleChange change)
    {
        ForgetClip(change);
        Editor.SetStyle(r.Sheet, r.Areas, change);
        Touch(r.Sheet, r.Area);
    }

    internal static int FromColor(Rgb c) => c.R | c.G << 8 | c.B << 16;

    internal static Rgb ToColor(int value) => value is >= 0 and <= 0xFFFFFF ? new Rgb((value & 0xFF) << 16 | value & 0xFF00 | value >> 16) : throw new VbaError(1004);

    /// <summary>The number of a colour among the 56 ones; of the nearest when it is none of them.</summary>
    internal int NumberOf(Rgb color)
    {
        var (best, distance) = (1, int.MaxValue);
        for (var i = 1; i <= 56; i++)
        {
            var c = Book.Styles.Colors.Numbered(i)!.Value;
            var d = (c.R - color.R) * (c.R - color.R) + (c.G - color.G) * (c.G - color.G) + (c.B - color.B) * (c.B - color.B);
            if (d < distance)
            {
                (best, distance) = (i, d);
            }
        }
        return best;
    }

    internal Rgb Numbered(int number) => Book.Styles.Colors.Numbered(number) ?? throw new VbaError(1004);

    /// <summary>The colours of the theme, as macros count them: dark 1 is the white one.</summary>
    internal Rgb Themed(int number) => number is >= 1 and <= 12 ? Book.Styles.Colors.Theme(number - 1) : throw new VbaError(1004);

    /// <summary>Another shade of the colour the cells have.</summary>
    internal static void Tint(double tint, Func<object?> of, Action<Rgb> make)
    {
        if (tint is < -1 or > 1)
        {
            throw new VbaError(1004);
        }
        if (tint != 0 && of() is Rgb color)
        {
            make(color.Tint(tint));
        }
    }

    internal void FitWidth(Sheet sheet, int first, int last) => Editor.FitWidth(sheet, first, last, c => (_hand == _home ? _layout : Editor.Layout)?.BestWidth(sheet, c));

    /// <summary>What a macro sets of Excel itself.</summary>
    internal Dictionary<string, object?> Settings { get; } = [];

    /// <summary>What it says to the user in passing, at the bottom of the window.</summary>
    public string Status => Settings.GetValueOrDefault("StatusBar") is string { Length: > 0 } s ? s.Length > 200 ? s[..200] + "…" : s : "";

    private readonly Dictionary<Sheet, VbaSorting> _sortings = [];

    /// <summary>What was last said to "Range.Sort" on a sheet: Excel takes it for what is left out the next time, but not whether there is a heading.</summary>
    internal Dictionary<Sheet, (bool[] Descending, int List, bool MatchCase, bool IsAcross)> LastSorted { get; } = [];

    internal VbaSorting SortingOf(Sheet sheet) => _sortings.TryGetValue(sheet, out var s) ? s : _sortings[sheet] = new VbaSorting(sheet);

    internal string? NameOf(VbaRange r) => Book.Names.FirstOrDefault(n => !n.IsBuiltIn && n.Tree is AreaNode { Sheet: { Book: null } on } a && Book.FindSheet(on.Name) == r.Sheet && a.At(0, 0) == r.Area)?.Name;

    /// <summary>The names of the workbook as Excel lists them: by the alphabet.</summary>
    internal static List<DefinedName> NamesOf(Workbook book) => [.. book.Names.Where(n => !n.IsBuiltIn && !n.IsHidden).OrderBy(n => n.Name, StringComparer.Create(book.Culture, ignoreCase: true))];

    internal List<DefinedName> SeenNames => NamesOf(Book);

    internal bool CanBeCalled(DefinedName old, string name) => !Editor.IsOfSlicer(old) && Editor.IsValidName(name) && Book.FindTable(name) is null && !Book.Names.Any(n => !ReferenceEquals(n, old) && n.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    internal void DefineName(string name, VbaRange r)
    {
        if (!Editor.IsValidName(name) || Book.FindTable(name) is not null || r.Areas.Count > 1)
        {
            throw new VbaError(1004);
        }
        Editor.DefineName(name, r.Sheet, r.Area);
        Touch(r.Sheet, r.Area);
    }

    /// <summary>A name for whatever a formula says, or for a plain value; or one that is there called differently (then without anything it stands for).</summary>
    internal void DefineName(DefinedName? old, string name, object? meant)
    {
        old ??= Book.Names.FirstOrDefault(n => n.Scope is null && !n.IsBuiltIn && n.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        string? text = null;
        if (meant is string odd && Matrix.Common.Ooxml.OoxmlPackage.Proper(odd) != odd)
        {
            // No file can hold it.
            throw new VbaError(1004);
        }
        if (meant is not null)
        {
            Node tree;
            if (meant is string s && s.StartsWith('='))
            {
                tree = Parser.TryParse(s[1..], FormulaSyntax.English, 0, 0, out var read) && read is not null ? read : throw new VbaError(1004);
                if (Editor.IsMoving(tree))
                {
                    // What such an address means depends on the active cell there and then, and later on the cell the name is used in.
                    throw Unsupported("Names RefersTo: A1");
                }
            }
            else
            {
                tree = Plain(meant) switch { string plain => new TextNode(plain), bool yes => new BoolNode(yes), var number => new NumberNode(Number(number)) };
            }
            text = "=" + Printer.Print(tree, Editor.Syntax, 0, 0);
        }
        try
        {
            Editor.SetName(old, name, text, Active, default);
        }
        catch (EditRefusedException e) when (e.Key.StartsWith("refused.name", StringComparison.Ordinal))
        {
            throw new VbaError(1004);
        }
        catch (FormulaException)
        {
            throw new VbaError(1004);
        }
        Touch(Active, Area.Of(0, 0));
    }

    /// <summary>
    /// "GoalSeek": whether a value has been found. More exact than Excel, which is content with a thousandth; and when there is none, the cell stays as it was, where Excel
    /// leaves the last thing it has tried.
    /// </summary>
    internal bool SeekGoal(VbaRange target, double goal, VbaRange changing)
    {
        if (!target.Area.IsSingle || !changing.Area.IsSingle || target.Areas.Count + changing.Areas.Count > 2)
        {
            throw new VbaError(1004);
        }
        Refresh();
        GoalSearch search;
        try
        {
            search = Editor.SeekGoal(target.Sheet, target.Area.TopLeft, goal, changing.Sheet, changing.Area.TopLeft).Run();
        }
        catch (EditRefusedException e) when (e.Key is "refused.goalNoFormula" or "refused.goalFormula" or "refused.goalText" or "refused.goalNumber")
        {
            throw new VbaError(1004);
        }
        if (search.End is not (GoalEnd.Found or GoalEnd.Already))
        {
            return false;
        }
        Editor.SetGoal(search, accept: true);
        Touch(changing.Sheet, changing.Area);
        return true;
    }

    // ---- Borders ----

    private static readonly (int Vba, LineStyle Thin, LineStyle Medium)[] Lines =
    [
        (1, LineStyle.Thin, LineStyle.Medium), (-4115, LineStyle.Dashed, LineStyle.MediumDashed), (4, LineStyle.DashDot, LineStyle.MediumDashDot), (5, LineStyle.DashDotDot, LineStyle.MediumDashDotDot),
        (-4118, LineStyle.Dotted, LineStyle.Dotted), (-4119, LineStyle.Double, LineStyle.Double), (13, LineStyle.SlantDashDot, LineStyle.SlantDashDot),
    ];

    internal static (int Line, int Weight) LineOf(LineStyle style) => style switch
    {
        LineStyle.None => (VbaConstants.None, 2),
        LineStyle.Hair => (1, 1),
        LineStyle.Thick => (1, 4),
        LineStyle.Double => (-4119, 4),
        _ => Lines.First(l => l.Thin == style || l.Medium == style) is var l && l.Thin == style ? (l.Vba, 2) : (l.Vba, -4138),
    };

    internal static LineStyle LineFor(int line, int weight)
    {
        if (line == VbaConstants.None || line == 0)
        {
            return LineStyle.None;
        }
        if (line == 1 && weight is 1 or 4)
        {
            return weight == 1 ? LineStyle.Hair : LineStyle.Thick;
        }
        return Lines.FirstOrDefault(l => l.Vba == line) is { Vba: not 0 } found ? weight is -4138 or 4 ? found.Medium : found.Thin : throw new VbaError(1004);
    }

    private static readonly Func<CellStyle, Edge> OnLeft = s => s.Left, OnRight = s => s.Right, OnTop = s => s.Top, OnBottom = s => s.Bottom;

    /// <summary>The line on one side of the cells: that of the first one.</summary>
    internal Edge EdgeOf(VbaRange r, int side)
    {
        var a = r.Area;
        var (row, col) = (side == 9 ? a.Row2 : a.Row1, side == 10 ? a.Col2 : a.Col1);
        var style = Book.Styles[r.Sheet.StyleAt(row, col)];
        var own = side switch { 7 or 1 => style.Left, 8 or 3 => style.Top, 9 or 4 => style.Bottom, 10 or 2 => style.Right, _ => default };
        if (!own.Visible && side is 1 or 2 or 3 or 4 or 7 or 8 or 9 or 10)
        {
            // Two cells side by side have one line between them, whichever of the two it was given to.
            var (y, x) = side switch { 7 or 1 => (row, col - 1), 8 or 3 => (row - 1, col), 9 or 4 => (row + 1, col), _ => (row, col + 1) };
            if (y < 0 || x < 0 || y >= A1.MaxRows || x >= A1.MaxCols)
            {
                return own;
            }
            var beside = Book.Styles[r.Sheet.StyleAt(y, x)];
            return side switch { 7 or 1 => beside.Right, 8 or 3 => beside.Bottom, 9 or 4 => beside.Top, _ => beside.Left };
        }
        return side switch { 7 or 1 => style.Left, 8 or 3 => style.Top, 9 or 4 => style.Bottom, 10 or 2 => style.Right, 11 => a.Cols > 1 ? style.Right : default, 12 => a.Rows > 1 ? style.Bottom : default, 5 => style.DiagonalDown, 6 => style.DiagonalUp, _ => throw new VbaError(1004) };
    }

    /// <summary>Changes the lines on one side of the cells, or (0) all of them.</summary>
    internal void Border(VbaRange r, int side, Func<Edge, Edge> change, bool onlyColor = false)
    {
        var s = r.Sheet;
        if (!onlyColor)
        {
            ForgetClip();
        }
        void Put(Area? part, Func<Edge, StyleChange> make, Edge edge)
        {
            if (part is { } a)
            {
                Editor.SetStyle(s, [a], make(edge));
            }
        }
        if (side is 5 or 6)
        {
            var now = EdgeOf(r, side);
            if (change(now) != now)
            {
                throw Unsupported(side == 5 ? "xlDiagonalDown" : "xlDiagonalUp");
            }
            return;
        }
        if (!r.Areas.Any(a => a.IsWholeCols || a.IsWholeRows))
        {
            Allow(r, 3_000_000);
        }
        foreach (var a in r.Areas)
        {
            var one = r.With(a);
            foreach (var at in side == 0 ? [7, 8, 9, 10, 11, 12] : new[] { side })
            {
                if (at == 11 && a.Cols < 2 || at == 12 && a.Rows < 2)
                {
                    continue;
                }
                var edge = change(EdgeOf(one, at));
                Area? Beside(int row, int col) => edge.Visible || row < 0 || col < 0 || row >= A1.MaxRows || col >= A1.MaxCols ? null : row == a.Row1 && col != a.Col1 ? new Area(a.Row1, col, a.Row2, col) : new Area(row, a.Col1, row, a.Col2);
                switch (at)
                {
                    case 7 or 1:
                        Put(a with { Col2 = a.Col1 }, e => new StyleChange { Left = e }, edge);
                        Put(Beside(a.Row1, a.Col1 - 1), e => new StyleChange { Right = e }, edge);
                        break;
                    case 8 or 3:
                        Put(a with { Row2 = a.Row1 }, e => new StyleChange { Top = e }, edge);
                        Put(Beside(a.Row1 - 1, a.Col1), e => new StyleChange { Bottom = e }, edge);
                        break;
                    case 9 or 4:
                        Put(a with { Row1 = a.Row2 }, e => new StyleChange { Bottom = e }, edge);
                        Put(Beside(a.Row2 + 1, a.Col1), e => new StyleChange { Top = e }, edge);
                        break;
                    case 10 or 2:
                        Put(a with { Col1 = a.Col2 }, e => new StyleChange { Right = e }, edge);
                        Put(Beside(a.Row1, a.Col2 + 1), e => new StyleChange { Left = e }, edge);
                        break;
                    case 11:
                        Put(a with { Col2 = a.Col2 - 1 }, e => new StyleChange { Right = e }, edge);
                        Put(a with { Col1 = a.Col1 + 1 }, e => new StyleChange { Left = e }, edge);
                        break;
                    case 12:
                        Put(a with { Row2 = a.Row2 - 1 }, e => new StyleChange { Bottom = e }, edge);
                        Put(a with { Row1 = a.Row1 + 1 }, e => new StyleChange { Top = e }, edge);
                        break;
                    default:
                        throw new VbaError(1004);
                }
            }
        }
        Touch(s, r.Area);
    }

    // ---- Rows, columns, cells ----

    internal void Insert(VbaRange r, object? shift)
    {
        if (r.Areas.Count > 1)
        {
            throw Unsupported("Areas.Insert");
        }
        var (s, a) = (r.Sheet, r.Area);
        if (_clip is { IsCut: false } && !_canBePutIn)
        {
            ForgetClip();
        }
        if (_clip is { IsCut: false, Hidden.Count: > 0 } filtered)
        {
            // Of a filtered list only what is seen was copied: in one piece it can be put in between, in several it cannot, and Excel puts in empty cells instead.
            var (first, last) = (filtered.Area.Row1, filtered.Area.Row2);
            while (filtered.Hidden.Contains(first))
            {
                first++;
            }
            while (filtered.Hidden.Contains(last))
            {
                last--;
            }
            if (filtered.Hidden.Any(h => h > first && h < last))
            {
                ForgetClip();
            }
            else
            {
                _clip = Editor.Copy(filtered.Sheet, filtered.Area with { Row1 = first, Row2 = last });
            }
        }
        var clip = _clip;
        if (clip is { IsCut: true })
        {
            throw Unsupported("Cut … Insert");
        }
        if (clip is not null)
        {
            if (clip.Sheet.Book != s.Book)
            {
                // The same rules as for pasting, and before anything is moved.
                CheckAcross(clip, new PasteHow());
            }
            // Copied cells are put in between: as many as were copied, or as many times as they fit exactly. Measured with Excel.
            var (rows, cols) = (clip.Area.Rows, clip.Area.Cols);
            var fits = (a.Rows == 1 || a.Rows % rows == 0) && (a.Cols == 1 || a.Cols % cols == 0);
            a = Checked(a.Row1, a.Col1, a.Row1 + (fits ? Math.Max(a.Rows, rows) : rows) - 1L, a.Col1 + (fits ? Math.Max(a.Cols, cols) : cols) - 1L);
        }
        // Without a word about it Excel moves cells to the right beside what was copied, and down below it; on another sheet, and for everything else, the shape decides.
        var near = clip?.Sheet == s ? clip : null;
        var down = shift is VbaMissing ? a.Row1 != near?.Area.Row1 && (a.Col1 == near?.Area.Col1 || a.Rows <= a.Cols) : Int(shift) switch { VbaConstants.Down => true, VbaConstants.ToRight => false, _ => throw new VbaError(1004) };
        var edit = a.IsWholeRows ? new StructureEdit(s, true, a.Row1, a.Rows) : a.IsWholeCols ? new StructureEdit(s, false, a.Col1, a.Cols)
            : down ? new StructureEdit(s, true, a.Row1, a.Rows) { Within = (a.Col1, a.Col2) } : new StructureEdit(s, false, a.Col1, a.Cols) { Within = (a.Row1, a.Row2) };
        if (clip is not null && clip.Sheet == s && (edit.Tears(clip.Area) || edit.Map(clip.Area) is not { } moved || moved.Rows != clip.Area.Rows || moved.Cols != clip.Area.Cols))
        {
            // Into the middle of what was copied: Excel does not do that either.
            throw new VbaError(1004);
        }
        Restructure(edit, () =>
        {
            if (a.IsWholeRows)
            {
                Editor.InsertRows(s, a.Row1, a.Rows);
            }
            else if (a.IsWholeCols)
            {
                Editor.InsertCols(s, a.Col1, a.Cols);
            }
            else
            {
                Editor.InsertCells(s, a, down);
            }
        });
        if (clip is not null)
        {
            Refresh();
            if (clip.Sheet.Book != s.Book)
            {
                Editor.Paste(clip.For(Book), s, a);
            }
            else
            {
                var from = clip.Sheet == s ? edit.Map(clip.Area) ?? throw new VbaError(1004) : clip.Area;
                Editor.Paste(Editor.Copy(clip.Sheet, from), s, a);
                _clip = Editor.Copy(clip.Sheet, from);
            }
            _canBePutIn = false;
            Touch(s, a);
            _hand.IsUnsettled = true;
        }
        Changed(s, a);
    }

    internal void Delete(VbaRange r, object? shift)
    {
        var s = r.Sheet;
        _clip = null;
        if (r.Areas.Count > 1 && r.Areas.All(a => a.IsWholeRows))
        {
            var rows = r.Areas.SelectMany(a => Enumerable.Range(a.Row1, a.Rows)).Distinct().Order().ToList();
            var were = r.Areas.ToList();
            Restructure(new StructureEdit(s, true, rows[0], -rows.Count) { Each = rows }, () => Editor.EditRows(s, rows, false));
            Changed(s, were);
            return;
        }
        if (r.Areas.Count > 1 && r.Areas.Any(a => r.Areas.Any(b => b != a && b.Overlaps(a))))
        {
            throw new VbaError(1004);
        }
        var all = r.Areas.ToList();
        // From the last one on, so that the others stay where they are.
        foreach (var a in r.Areas.OrderByDescending(a => a.Row1).ThenByDescending(a => a.Col1).ToList())
        {
            var up = shift is VbaMissing ? a.Rows <= a.Cols : Int(shift) switch { VbaConstants.Up => true, VbaConstants.ToLeft => false, _ => throw new VbaError(1004) };
            if (a.IsWholeRows)
            {
                Restructure(Editor.Deleting(s, a.Row1, a.Rows), () => Editor.DeleteRows(s, a.Row1, a.Rows));
            }
            else if (a.IsWholeCols)
            {
                Restructure(new StructureEdit(s, false, a.Col1, -a.Cols), () => Editor.DeleteCols(s, a.Col1, a.Cols));
            }
            else
            {
                Restructure(up ? new StructureEdit(s, true, a.Row1, -a.Rows) { Within = (a.Col1, a.Col2) } : new StructureEdit(s, false, a.Col1, -a.Cols) { Within = (a.Row1, a.Row2) }, () => Editor.DeleteCells(s, a, up));
            }
        }
        _hand.IsUnsettled = true;
        Changed(s, all);
    }

    // ---- Copying ----

    internal void Copy(VbaRange r, object? to, bool cut)
    {
        if (r.Areas.Count > 1)
        {
            throw Unsupported("Areas.Copy");
        }
        // Formulas are copied with their results.
        Refresh();
        var clip = cut ? Editor.Cut(r.Sheet, r.Area) : Editor.Copy(r.Sheet, r.Area);
        if (to is VbaMissing)
        {
            _clip = clip;
            _canBePutIn = true;
            return;
        }
        Paste(clip, to as VbaRange ?? throw new VbaError(1004));
        ForgetClip();
    }

    private void Paste(Clip clip, VbaRange to, PasteHow? how = null)
    {
        if (to.On != _hand.Book)
        {
            InBook(to.Sheet, () => Paste(clip, to, how));
            return;
        }
        Refresh();
        if (clip.Sheet.Book != Book)
        {
            CheckAcross(clip, how ?? new PasteHow());
            clip = clip.For(Book);
        }
        var areas = to.Areas;
        if (areas.Count > 1 && (clip.IsCut || clip.Area.Count * (double)areas.Count > 3_000_000))
        {
            throw clip.IsCut ? new VbaError(1004) : new EditRefusedException("refused.tooMany");
        }
        if (areas.Count > 1)
        {
            Allow(to, 3_000_000);
        }
        var into = new List<Area>();
        foreach (var a in areas)
        {
            // It goes into each of them, as in Excel.
            var got = Editor.Paste(clip, to.Sheet, a, how ?? new PasteHow());
            into.Add(got);
            Touch(to.Sheet, got);
        }
        _hand.IsUnsettled = true;
        if (clip.IsCut)
        {
            Touch(clip.Sheet, clip.Area);
            _clip = null;
            Changed(clip.Sheet, clip.Area);
        }
        Changed(to.Sheet, into);
    }

    /// <summary>
    /// Into another workbook only what means the same there: a formula that names a sheet, a name or a table would point back to the first workbook in Excel, and no macro may
    /// write such a formula.
    /// </summary>
    private void CheckAcross(Clip clip, PasteHow how)
    {
        // The workbook it comes from has to be open to the macro as well, and for cutting not only for reading.
        var from = Of(clip.Sheet.Book);
        if (clip.IsCut && from.IsReadOnly)
        {
            throw new MacroRefusedException("macro.vba.onlyRead");
        }
        if (clip.IsCut)
        {
            // The program itself does not move cells from one workbook to another; it would only copy them.
            throw Unsupported("Cut … Workbooks");
        }
        if (how.HasContents && how.What is not (PasteWhat.Values or PasteWhat.ValuesAndNumbers) && clip.Cells.Values.Any(c => c.Formula is { } f && (f.Tree is null || Rewriter.Any(f.Tree, n => n is NameNode or TableNode or AreaNode { Sheet: not null }))))
        {
            throw new MacroRefusedException("macro.vba.across");
        }
    }

    /// <summary>What is to be pasted. Excel remembers the place and not what stood there: what was written into it since the copying comes along (measured).</summary>
    private Clip Copied()
    {
        var clip = _clip ?? throw new VbaError(1004);
        if (clip.IsCut)
        {
            return clip;
        }
        RefreshAll();
        return _clip = Editor.Copy(clip.Sheet, clip.Area);
    }

    internal void PasteOn(Sheet sheet, object? to, bool link)
    {
        var clip = Copied();
        var place = to is VbaMissing ? SelectionOn(sheet).Cells : to as VbaRange ?? throw new VbaError(1004);
        if (link && clip.IsCut)
        {
            throw new VbaError(1004);
        }
        Paste(clip, place, link ? new PasteHow(PasteWhat.Formulas) { Linked = true } : null);
        _canBePutIn = false;
        if (to is VbaMissing && sheet == _front.Active)
        {
            var a = place.Area;
            Select(place.With(Checked(a.Row1, a.Col1, a.Row1 + Math.Max(a.Rows, clip.Area.Rows) - 1L, a.Col1 + Math.Max(a.Cols, clip.Area.Cols) - 1L)));
        }
    }

    internal void PasteSpecial(VbaRange to, int what, int operation, bool skipBlanks, bool transpose)
    {
        var clip = Copied();
        if (clip.IsCut)
        {
            throw new VbaError(1004);
        }
        // Here a single cell gets into the rows a filter hides as well, unlike with "Copy" and "Paste"; numbers in texts are read in English.
        Paste(clip, to, new PasteHow(what switch
        {
            -4104 or 13 => PasteWhat.All, -4163 => PasteWhat.Values, -4123 => PasteWhat.Formulas, -4122 => PasteWhat.Formats, 7 => PasteWhat.ButBorders, 8 => PasteWhat.Widths,
            11 => PasteWhat.FormulasAndNumbers, 12 => PasteWhat.ValuesAndNumbers, -4144 => PasteWhat.Notes, 6 => PasteWhat.Checks, 14 => throw Unsupported("PasteSpecial"), _ => throw new VbaError(1004),
        })
        {
            Sum = operation switch { VbaConstants.None => PasteSum.None, 2 => PasteSum.Add, 3 => PasteSum.Subtract, 4 => PasteSum.Multiply, 5 => PasteSum.Divide, _ => throw new VbaError(1004) },
            SkipBlanks = skipBlanks, Turned = transpose, OverHidden = true, NumberOf = InEnglish,
        });
        _canBePutIn = false;
    }

    internal bool HasClip => _clip is not null;

    /// <summary>
    /// What was copied can be pasted until cells are cleared, sorted, merged, filled or grouped, get another look (their colours do not count), the sheet is calculated or its
    /// pages are set; writing into cells does not end it. Measured with Excel.
    /// </summary>
    internal void ForgetClip() => _clip = null;

    /// <summary>Fills the rest of a column after its examples. Where Excel finds nothing in common it is error 1004, and so it is here.</summary>
    internal void FlashFill(VbaRange r)
    {
        try
        {
            var plan = Editor.FillByExample(r.Sheet, r.Area.TopLeft);
            var filled = new Area(plan.Rows[0].Row, plan.Column, plan.Rows[^1].Row, plan.Column);
            Touch(r.Sheet, filled);
            Changed(r.Sheet, filled);
        }
        catch (EditRefusedException e) when (e.Key.Contains("flash", StringComparison.Ordinal))
        {
            throw new VbaError(1004);
        }
    }

    internal void Fill(VbaRange r, object? to, int how)
    {
        var target = to as VbaRange ?? throw new VbaError(1004);
        if (how == 11)
        {
            FlashFill(target);
            return;
        }
        if (how is < 0 or > 11)
        {
            throw Unsupported("AutoFill Type");
        }
        ForgetClip();
        // It grows in one direction only.
        if (target.Sheet != r.Sheet || r.Areas.Count > 1 || target.Areas.Count > 1 || !target.Area.Contains(r.Area) || target.Area == r.Area || target.Area.Rows != r.Area.Rows && target.Area.Cols != r.Area.Cols)
        {
            throw new VbaError(1004);
        }
        Editor.Fill(r.Sheet, r.Area, target.Area, how switch
        {
            0 => FillHow.Usual, 1 => FillHow.Copy, 2 => FillHow.Series, 3 => FillHow.Formats, 4 => FillHow.Values, 5 => FillHow.Days, 6 => FillHow.Weekdays, 7 => FillHow.Months, 8 => FillHow.Years, 9 => FillHow.Line, _ => FillHow.Growth,
        }, overHidden: true);
        Touch(r.Sheet, target.Area);
        _hand.IsUnsettled = true;
        // Told is only what is new, not the examples it was made of.
        var (a, b) = (r.Area, target.Area);
        Changed(r.Sheet, a.Rows != b.Rows ? new[] { b with { Row2 = a.Row1 - 1 }, b with { Row1 = a.Row2 + 1 } }.Where(x => x.Row2 >= x.Row1).ToList() : [.. new[] { b with { Col2 = a.Col1 - 1 }, b with { Col1 = a.Col2 + 1 } }.Where(x => x.Col2 >= x.Col1)]);
    }

    /// <summary>The first row or column goes into all the others.</summary>
    internal void FillFrom(VbaRange r, Func<Area, Area> source)
    {
        ForgetClip();
        Allow(r, 3_000_000);
        foreach (var a in r.Areas)
        {
            Editor.Fill(r.Sheet, source(a), a, true);
            Touch(r.Sheet, a);
        }
        _hand.IsUnsettled = true;
        Changed(r.Sheet, r.Areas);
    }

    // ---- Lists ----

    /// <summary>For what makes no sense with several of them.</summary>
    internal static VbaRange OnePiece(VbaRange r) => r.Areas.Count == 1 ? r : throw new VbaError(1004);

    /// <summary>The lists of words to sort by: first those of the calendar, then what the macro adds.</summary>
    internal List<string[]> OrderLists => _orderLists ??= MakeOrderLists();

    private List<string[]>? _orderLists;

    private List<string[]> MakeOrderLists()
    {
        var c = Book.Culture.DateTimeFormat;
        // Excel begins the week of its lists with the first day of the language, and leaves the dots of short names out.
        string[] Days(string[] names) => [.. Enumerable.Range(0, 7).Select(i => names[((int)c.FirstDayOfWeek + i) % 7])];
        return [Days(c.AbbreviatedDayNames), [.. Days(c.DayNames).Select(d => char.ToUpper(d[0], Book.Culture) + d[1..])], [.. c.AbbreviatedMonthNames[..12].Select(m => m.TrimEnd('.'))], [.. c.MonthNames[..12]]];
    }

    internal void AddOrderList(object? words)
    {
        var plain = words is VbaRange cells ? Value(cells) : Plain(words);
        if (plain is not VbaArray list || list.Data.Length is 0 or > Macros.SortStep.MostWords || OrderLists.Count >= 100)
        {
            throw new VbaError(1004);
        }
        OrderLists.Add([.. Enumerable.Range(0, list.Data.Length).Select(i => Text(list.At(i))).Where(t => t.Length > 0)]);
    }

    internal void DropOrderList(int number)
    {
        // Those of the calendar cannot be taken away.
        if (number <= 4 || number > OrderLists.Count)
        {
            throw new VbaError(1004);
        }
        OrderLists.RemoveAt(number - 1);
    }

    internal void Sort(Sheet sheet, Area area, IReadOnlyList<VbaSortField> keys, int header, bool matchCase = false, bool across = false)
    {
        Refresh();
        area = area.IsSingle ? Editor.Region(sheet, area) : area.Intersect(UsedArea(sheet)) ?? area;
        var by = new List<SortKey>();
        foreach (var k in keys)
        {
            var key = k.Key;
            if (key.Sheet != sheet || (across ? key.Area.Row1 < area.Row1 || key.Area.Row1 > area.Row2 : key.Area.Col1 < area.Col1 || key.Area.Col1 > area.Col2))
            {
                throw new VbaError(1004);
            }
            // A list there is none of means the usual order.
            IReadOnlyList<string>? order = k.CustomOrder switch
            {
                null or "" => null,
                string words => words.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 and <= Macros.SortStep.MostWords } all ? all : null,
                var number => Int(number) is >= 1 and var n && n <= OrderLists.Count ? OrderLists[n - 1] : null,
            };
            by.Add(new SortKey(across ? key.Area.Row1 - area.Row1 : key.Area.Col1 - area.Col1, k.Descending)
            {
                On = k.SortOn switch { 1 => SortOn.Fill, 2 => SortOn.Text, _ => SortOn.Values }, Color = k.Color, Order = order, MatchCase = matchCase, TextAsNumbers = k.TextAsNumbers,
            });
        }
        ForgetClip();
        // There is no heading for columns: what is said about one does not count then.
        Editor.Sort(sheet, area, by, !across && (header == 1 || header == 0 && Editor.LooksLikeHeader(sheet, area)), across);
        Touch(sheet, area);
        _hand.IsUnsettled = true;
    }

    internal void Filter(VbaRange r, object? field, object? first, int operation, object? second)
    {
        OnePiece(r);
        ForgetClip();
        var s = r.Sheet;
        Refresh();
        var there = s.Filters.FirstOrDefault(f => f.Area.Overlaps(r.Area));
        // Rows below everything that is written do not belong to the list.
        var area = r.Area.Rows > 1 && !r.Area.IsWholeCols && s.UsedArea.Row2 is var end && end > r.Area.Row1 && end < r.Area.Row2 ? r.Area with { Row2 = end } : r.Area;
        if (field is VbaMissing)
        {
            Editor.ToggleFilter(s, area);
            Touch(s, area);
            return;
        }
        if (there.Filter is null)
        {
            if (s.FilterArea is { } other)
            {
                // A sheet has only one; it moves to these cells.
                Editor.ToggleFilter(s, other);
            }
            Editor.ToggleFilter(s, area);
            there = s.Filters.FirstOrDefault(f => f.Area.Overlaps(area));
        }
        var column = Int(field) - 1;
        if (there.Filter is null || column < 0 || column >= there.Area.Cols)
        {
            throw new VbaError(1004);
        }
        var cells = new Area(there.Area.Row1 + 1, there.Area.Col1 + column, there.Area.Row2, there.Area.Col1 + column);
        var choice = ChoiceOf(first, operation, second, s, cells);
        if ((choice?.Top is not null || choice?.Period is FilterChoice.AboveAverage or FilterChoice.BelowAverage) && Book.Calculator.ValuesIn(s, cells) is var values && (values.Any(v => v.Value.IsError) || !values.Any(v => v.Value.IsNumber)))
        {
            throw new VbaError(1004);
        }
        Editor.SetFilter(s, there.Area, there.Table, column, choice);
        Touch(s, there.Area);
    }

    private FilterChoice? ChoiceOf(object? first, int operation, object? second, Sheet sheet, Area cells)
    {
        int Number(object? v)
        {
            var plain = Plain(v);
            var n = plain is string text ? InEnglish(text) ?? double.NaN : plain is null or bool or VbaErrorValue or VbaArray ? double.NaN : Convert.ToDouble(plain);
            return n == Math.Floor(n) && Math.Abs(n) <= int.MaxValue ? (int)n : throw new VbaError(1004);
        }
        switch (operation)
        {
            case 1 or 2 when first is VbaMissing:
                return null;
            case 3 or 4 or 5 or 6:
                return Number(first is VbaMissing ? 10 : first) is >= 1 and <= TopChoice.Most and var many ? new FilterChoice { Top = new TopChoice(many, operation is 4 or 6, operation is 5 or 6) } : throw new VbaError(1004);
            case 7:
                return Chosen(first is VbaMissing ? [] : Plain(first) is VbaArray list ? [.. Enumerable.Range(0, list.Data.Length).Select(i => list.At(i)).Where(IsWritten).Select(Written)] : [Written(first)], second);
            case 8 or 9:
                return new FilterChoice { Color = new ColorChoice(ToColor(first is VbaMissing ? 0 : Number(first)), operation == 9) };
            case 12 or 13:
                return new FilterChoice { Color = new ColorChoice(null, operation == 13) };
            case 11:
                return new FilterChoice
                {
                    Period = Number(first) switch
                    {
                        >= 1 and <= 16 and var n => DayPeriod.Moving[n - 1], >= 17 and <= 32 and var n => DayPeriod.Seasons[n - 17], 33 => FilterChoice.AboveAverage, 34 => FilterChoice.BelowAverage, _ => throw new VbaError(1004),
                    },
                };
            case not (1 or 2):
                throw Unsupported("AutoFilter Operator");
        }
        var rules = new List<FilterRule> { RuleOf(first) };
        if (second is not VbaMissing)
        {
            rules.Add(RuleOf(second));
        }
        // What is to be equal is compared with what the cells show, not with what is in them: "5" is not found where 5.00 stands.
        return rules.TrueForAll(x => x.Operator == "equal" && x.Value.IndexOfAny(['*', '?', '~']) < 0) && (rules.Count == 1 || operation == 2) ? Chosen([.. new[] { first, second }.Take(rules.Count).Select(Written)], VbaMissing.Value) : new FilterChoice { Rules = rules, And = operation == 1, IsPlain = true };

        // Numbers in an array are never found, only texts are.
        bool IsWritten(object? v) => Plain(v) is null or string or bool;

        string Written(object? v)
        {
            var plain = Plain(v);
            var text = plain switch
            {
                VbaDate d => (Serial.ToDateTime(d.Days) ?? throw new VbaError(1004)).ToString(d.Days == Math.Floor(d.Days) ? "M/d/yyyy" : "M/d/yyyy h:mm:ss tt", CultureInfo.InvariantCulture),
                null or string or bool => Text(plain),
                VbaErrorValue or VbaArray => throw new VbaError(1004),
                _ => Convert.ToDouble(plain).ToString("R", CultureInfo.InvariantCulture),
            };
            return text.StartsWith('=') ? text[1..] : text;
        }

        FilterChoice Chosen(List<string> texts, object? days)
        {
            // A day that is written "2024.01.15" in Excel is "2024. 01. 15." here.
            var wanted = texts.Where(t => t.Length > 0).SelectMany(t => DateTime.TryParseExact(t, "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && Book.Culture.TwoLetterISOLanguageName == "hu" ? new[] { t, day.ToString("d", Book.Culture) } : [t])
                .ToHashSet(StringComparer.CurrentCultureIgnoreCase);
            // Those no cell shows are left out: a file is read more generously than a macro.
            var shown = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            foreach (var (row, col, _) in Book.Calculator.ValuesIn(sheet, cells))
            {
                WorkGuard.Tick(8);
                shown.Add(Editor.Shown(sheet, row, col));
            }
            wanted.IntersectWith(shown);
            return new FilterChoice { Values = wanted, Blanks = texts.Contains(""), Days = days is VbaMissing ? null : DaysOf(days) };
        }
    }

    /// <summary>Days as "how exactly, which one, how exactly, which one…": 0 a year, 1 a month, 2 a day, 3 an hour, 4 a minute, 5 a second.</summary>
    private List<DayPart> DaysOf(object? given)
    {
        if (Plain(given) is not VbaArray { Data.Length: > 0 } list || list.Data.Length % 2 != 0)
        {
            throw new VbaError(1004);
        }
        var parts = new List<DayPart>();
        for (var i = 0; i < list.Data.Length; i += 2)
        {
            WorkGuard.Tick();
            var day = Plain(list.At(i + 1)) switch
            {
                VbaDate d => Serial.ToDateTime(d.Days),
                string text when DateTime.TryParse(text, English, DateTimeStyles.None, out var read) => read,
                _ => null,
            } ?? throw new VbaError(1004);
            parts.Add(Int(list.At(i)) switch
            {
                0 => new DayPart(day.Year), 1 => new DayPart(day.Year, day.Month), 2 => new DayPart(day.Year, day.Month, day.Day), 3 => new DayPart(day.Year, day.Month, day.Day, day.Hour),
                4 => new DayPart(day.Year, day.Month, day.Day, day.Hour, day.Minute), 5 => new DayPart(day.Year, day.Month, day.Day, day.Hour, day.Minute, day.Second), _ => throw new VbaError(1004),
            });
        }
        return parts;
    }

    /// <summary>What a column is filtered by, in the words of Excel; null when it is not.</summary>
    internal (int Operation, object? First, object? Second)? FilterOf(VbaFilter f)
    {
        if (f.Sheet.Element("autoFilter") is not { } filter || !Editing.Editor.HasCondition(filter, f.Column))
        {
            return null;
        }
        var (choice, _) = Editor.FilterChoiceOf(filter, f.Column);
        switch (choice)
        {
            case { Values: { } values, Days: null or { Count: 0 } }:
                List<object?> all = [.. values.Select(v => "=" + v)];
                if (choice.Blanks)
                {
                    all.Add("=");
                }
                return all.Count switch { 1 => (0, all[0], null), 2 => (2, all[0], all[1]), _ => (7, VbaArray.Of(all, 1), null) };
            case { Rules: { Count: > 0 } rules }:
                // As the file has them, not as they are written here.
                rules = [.. filter.Descendants().Where(e => e.Name.LocalName == "customFilter" && (string?)e.Parent?.Parent?.Attribute("colId") == f.Column.ToString(CultureInfo.InvariantCulture)).Select(e => new FilterRule((string?)e.Attribute("operator") ?? "equal", (string?)e.Attribute("val") ?? ""))];
                string Rule(FilterRule r) => (r.Operator switch { "notEqual" => "<>", "greaterThan" => ">", "greaterThanOrEqual" => ">=", "lessThan" => "<", "lessThanOrEqual" => "<=", _ => "=" }) + r.Value;
                return rules.Count == 1 ? (0, Rule(rules[0]), null) : (choice.And ? 1 : 2, Rule(rules[0]), Rule(rules[1]));
            case { Top: { } top }:
                var limit = (string?)filter.Descendants().FirstOrDefault(e => e.Name.LocalName == "top10" && (string?)e.Parent?.Attribute("colId") == f.Column.ToString(CultureInfo.InvariantCulture))?.Attribute("filterVal");
                return ((top.Smallest, top.Percent) switch { (false, false) => 3, (true, false) => 4, (false, true) => 5, _ => 6 }, (top.Smallest ? "<=" : ">=") + limit, null);
            case { Period: { } period }:
                return (11, period == FilterChoice.AboveAverage ? 33 : period == FilterChoice.BelowAverage ? 34 : DayPeriod.Season(period) is null ? DayPeriod.Moving.ToList().IndexOf(period) + 1 : DayPeriod.Seasons.ToList().IndexOf(period) + 17, null);
            default:
                throw Unsupported("AutoFilter.Filters");
        }
    }

    private FilterRule RuleOf(object? criterion)
    {
        var plain = Plain(criterion);
        var text = plain is double or float or decimal or VbaCurrency or VbaDate ? "=" + Convert.ToDouble(plain).ToString("R", CultureInfo.InvariantCulture) : Text(plain);
        var (name, length) = text switch
        {
            ['<', '>', ..] => ("notEqual", 2), ['>', '=', ..] => ("greaterThanOrEqual", 2), ['<', '=', ..] => ("lessThanOrEqual", 2), ['>', ..] => ("greaterThan", 1), ['<', ..] => ("lessThan", 1), ['=', ..] => ("equal", 1), _ => ("equal", 0),
        };
        var value = text[length..];
        // Numbers and dates are written the English way in a macro.
        return new FilterRule(name, InEnglish(value) is { } number ? number.ToString("R", CultureInfo.InvariantCulture) : value);
    }

    internal void RemoveRepeats(VbaRange r, object? columns, int header)
    {
        OnePiece(r);
        Refresh();
        var (s, a) = (r.Sheet, r.Area.IsSingle ? Editor.Region(r.Sheet, r.Area) : r.Area.Intersect(UsedArea(r.Sheet)) ?? r.Area);
        List<int> by = columns is VbaMissing ? [.. Enumerable.Range(0, a.Cols)] : Plain(columns) is VbaArray list ? [.. Enumerable.Range(0, list.Data.Length).Select(i => Int(list.At(i)) - 1)] : [Int(columns) - 1];
        if (by.Count == 0 || by.Exists(c => c < 0 || c >= a.Cols))
        {
            throw new VbaError(1004);
        }
        var place = new ListPlace(s, a, header == 1 || header == 0 && Editor.LooksLikeHeader(s, a));
        var found = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var row = place.Data.Row1; row <= place.Data.Row2; row++)
        {
            var key = string.Concat(by.Select(c => ValueAt(s, row, a.Col1 + c) is var v ? (char)('0' + (int)v.Kind) + v.ToString().Length.ToString(CultureInfo.InvariantCulture) + ":" + v : ""));
            (found.TryGetValue(key, out var rows) ? rows : found[key] = []).Add(row);
        }
        var repeats = new Repeats(place, by, [.. found.Values.Where(g => g.Count > 1)]);
        if (repeats.Extra.Count > 0)
        {
            ForgetClip();
            Editor.RemoveRepeats(repeats);
            Touch(s, a);
            _hand.IsUnsettled = true;
            Changed(s, a);
        }
    }

    // ---- Finding ----

    /// <summary>As Excel has it, nothing longer than this can be looked for.</summary>
    private const int LongestSought = 255;

    private static Regex PatternOf(string text, bool whole, bool matchCase)
    {
        if (text.Length > LongestSought)
        {
            throw new VbaError(13);
        }
        var sb = new System.Text.StringBuilder(whole ? @"\A" : "");
        for (var i = 0; i < text.Length; i++)
        {
            sb.Append(text[i] switch
            {
                '~' when i + 1 < text.Length && text[i + 1] is '*' or '?' or '~' => Regex.Escape(text[++i].ToString()),
                '*' => "(?s:.*)",
                '?' => "(?s:.)",
                var c => Regex.Escape(c.ToString()),
            });
        }
        return new Regex(sb.Append(whole ? @"\z" : "").ToString(), RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase));
    }

    /// <summary>The next cell with something in it, after a given one and then from the beginning again.</summary>
    internal VbaObject Find(VbaRange r, object? what, object? after, int? lookIn, int? lookAt, int? order, int? direction, bool matchCase)
    {
        _sought = new FindOptions(Text(what)) { WholeCell = (lookAt ?? (_sought?.WholeCell == true ? 1 : 2)) == 1, MatchCase = matchCase };
        _how = (lookIn switch { null => _how.InFormulas, -4123 => true, -4163 => false, _ => throw Unsupported("Find LookIn") }, (order ?? (_how.ByColumns ? 2 : 1)) == 2, direction == 2);
        return FindNext(r, after, _how.Backwards);
    }

    internal VbaObject FindNext(VbaRange r, object? after, bool backwards)
    {
        if (_sought is not { Text.Length: > 0 } o)
        {
            throw new VbaError(1004);
        }
        var s = r.Sheet;
        var used = UsedArea(s);
        var pattern = PatternOf(o.Text, o.WholeCell, o.MatchCase);
        var from = after is VbaMissing ? r.Area.TopLeft : after is VbaRange a && a.Sheet == s && r.Areas.Any(x => x.Contains(a.Area.TopLeft)) ? a.Area.TopLeft : throw new VbaError(1004);
        long Order(int row, int col) => _how.ByColumns ? ((long)col << 21) | (uint)row : ((long)row << 15) | (uint)col;
        var here = Order(from.Row, from.Col);
        (long Order, int Row, int Col)? next = null, first = null;
        foreach (var area in r.Areas)
        {
            if (area.Intersect(used) is not { } part)
            {
                continue;
            }
            foreach (var (row, col, _) in Book.Calculator.ValuesIn(s, part).ToList())
            {
                var at = Order(row, col);
                var isAhead = backwards ? at < here : at > here;
                bool IsNearer((long Order, int, int)? than) => than is not { } t || (backwards ? at > t.Order : at < t.Order);
                if (!(isAhead ? IsNearer(next) : next is null && IsNearer(first)))
                {
                    continue;
                }
                var text = _how.InFormulas ? (string)Formula(s, row, col)! : Editor.Shown(s, row, col);
                WorkGuard.Tick(text.Length / 4 + 16);
                // What is looked for may be written the English way or, as a number or a day out of a variable, in that of the user.
                if (pattern.IsMatch(text) || _how.InFormulas && Editor.EditText(s, row, col) is var typed && typed != text && pattern.IsMatch(typed))
                {
                    if (isAhead)
                    {
                        next = (at, row, col);
                    }
                    else
                    {
                        first = (at, row, col);
                    }
                }
            }
        }
        return (next ?? first) is var (_, y, x) ? r.With(Area.Of(y, x)) : VbaObject.Nothing;
    }

    internal void Replace(VbaRange r, string what, string with, bool whole, bool matchCase)
    {
        if (what.Length == 0)
        {
            throw new VbaError(1004);
        }
        var s = r.Sheet;
        var used = UsedArea(s);
        var pattern = PatternOf(what, whole, matchCase);
        foreach (var (row, col, cell) in (r.Areas is [{ IsSingle: true }] ? r.Areas : Editing.Editor.WithoutFiltered(s, r.Areas)).Select(a => a.Intersect(used)).OfType<Area>().SelectMany(a => s.Cells.In(a)).ToList())
        {
            if (cell.IsBlank)
            {
                continue;
            }
            var text = (string)Formula(s, row, col)!;
            WorkGuard.Tick(text.Length / 4 + 16);
            // What would be too long for a cell is not even put together.
            if ((long)pattern.Count(text) * with.Length > FunctionTable.MaxText)
            {
                continue;
            }
            var now = pattern.Replace(text, _ => with);
            if (now != text && now.Length <= FunctionTable.MaxText)
            {
                Write(Cells(s, Area.Of(row, col)), now);
            }
        }
    }

    /// <summary>Only some of the cells: the empty ones, those with formulas, those that can be seen.</summary>
    internal VbaRange Special(VbaRange r, int kind, int values)
    {
        var s = r.Sheet;
        var used = UsedArea(s);
        if (kind == 11)
        {
            return Cells(s, Area.Of(used.Row2, used.Col2));
        }
        var from = r.Areas.Count == 1 && r.Area.IsSingle ? [used] : r.Areas;
        Func<int, int, bool> fits = kind switch
        {
            4 => (row, col) => !IsFilled(s, row, col),
            2 => (row, col) => s.Cells.Get(row, col) is { Formula: null, Constant: { IsEmpty: false } v } && IsOf(v),
            -4123 => (row, col) => s.Cells.Get(row, col)?.Formula is not null && IsOf(s.ValueAt(row, col)),
            12 => (row, col) => !s.Cells.Props(row).Hidden && s.ColumnAt(col) is not { Hidden: true },
            -4144 => (row, col) => s.Notes.At(row, col) is not null,
            _ => throw Unsupported("SpecialCells"),
        };
        var found = new List<Area>();
        foreach (var a in from.Select(x => x.Intersect(used)).OfType<Area>())
        {
            // Pieces of a row become one area with the same pieces of the row above.
            for (var row = a.Row1; row <= a.Row2; row++)
            {
                WorkGuard.Tick(a.Cols);
                for (var col = a.Col1; col <= a.Col2; col++)
                {
                    if (!fits(row, col))
                    {
                        continue;
                    }
                    var end = col;
                    while (end < a.Col2 && fits(row, end + 1))
                    {
                        end++;
                    }
                    WorkGuard.Tick(1 + found.Count / 4);
                    var above = found.Count <= VbaRange.MostAreas ? found.FindLastIndex(x => x.Row2 == row - 1 && x.Col1 == col && x.Col2 == end) : throw new EditRefusedException("refused.tooMany");
                    if (above >= 0)
                    {
                        found[above] = found[above] with { Row2 = row };
                    }
                    else
                    {
                        found.Add(new Area(row, col, row, end));
                    }
                    col = end;
                }
            }
        }
        return found.Count > 0 ? r.With(found) : throw new VbaError(1004);

        bool IsOf(CellValue v) => (values & v.Kind switch { ValueKind.Number => 1, ValueKind.Text => 2, ValueKind.Bool => 4, ValueKind.Error => 16, _ => 2 }) != 0;
    }

    // ---- Functions of the cells ----

    private Val ToVal(object? value)
    {
        switch (value)
        {
            case VbaRange r:
                return new RefVal([.. r.Areas.Select(a => (r.Sheet, a))]);
            case VbaObject o:
                return ToVal(Plain(o));
            case VbaArray { Bounds.Length: 1 or 2, Data.Length: > 0 } a:
                var (rows, cols) = a.Bounds.Length == 1 ? (1, a.Data.Length) : (a.Bounds[0].High - a.Bounds[0].Low + 1, a.Bounds[1].High - a.Bounds[1].Low + 1);
                var all = new ArrayVal(rows, cols);
                for (var i = 0; i < a.Data.Length; i++)
                {
                    all[i % rows, i / rows] = InFormula(a.At(i));
                }
                return all;
            case VbaArray:
                throw new VbaError(1004);
            default:
                return InFormula(value);
        }

        CellValue InFormula(object? v) => v switch { null => CellValue.Empty, string s => s, VbaObject o => InFormula(Plain(o)), VbaArray => throw new VbaError(1004), VbaNull => throw new VbaError(94), _ => ToCell(v).Value };
    }

    private object? FromVal(Val v, Eval eval)
    {
        if (v.Ref is { } r)
        {
            return r.Areas.All(a => a.Sheet == r.Sheet) ? new VbaRange(this, r.Sheet, [.. r.Areas.Select(a => a.Area)]) : throw new VbaError(1004);
        }
        if (v.IsSingle)
        {
            return FromCell(v.Single);
        }
        var a = eval.ToArray(v);
        var isRow = a.Rows == 1;
        var all = new VbaArray(VbaType.Variant, isRow ? [(1, a.Cols)] : [(1, a.Rows), (1, a.Cols)]);
        for (var i = 0; i < all.Data.Length; i++)
        {
            all.Data[i] = FromCell(a[i % a.Rows, i / a.Rows]);
        }
        return all;
    }

    /// <summary>These want cells, and not only their values.</summary>
    private static readonly HashSet<string> s_overCells = ["COUNTIF", "COUNTIFS", "SUMIF", "SUMIFS", "AVERAGEIF", "AVERAGEIFS", "COUNTBLANK"];

    /// <summary>These are handed texts: a number is written down by the macro first, in the way of the language.</summary>
    private static readonly HashSet<string> s_ofTexts = ["CLEAN", "FIND", "PROPER", "REPT", "REPLACE", "SEARCH", "SUBSTITUTE", "TRIM"];

    /// <summary>Works out one of the functions of the cells with the values of a macro.</summary>
    internal object? Calculate(FunctionInfo f, object?[] args, bool raises)
    {
        // Cells of any of the workbooks may be among them.
        RefreshAll();
        Refresh();
        if (raises && s_overCells.Contains(f.Name) && args.Length > 0 && args[0] is not VbaRange)
        {
            throw new VbaError(424);
        }
        Scope? scope = null;
        var given = new List<Node>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] is VbaMissing)
            {
                given.Add(new MissingNode());
                continue;
            }
            // A name nobody could have written into a formula.
            var name = "\u0001" + i.ToString(CultureInfo.InvariantCulture);
            scope = new Scope(name, ToVal(raises && s_ofTexts.Contains(f.Name) && Plain(args[i]) is var plain && VbaConvert.IsNumber(plain) ? Convert.ToText(plain) : args[i]), scope);
            given.Add(new NameNode(null, name));
        }
        if (given.Count < f.Min || given.Count > f.Max)
        {
            throw new VbaError(450);
        }
        var eval = new Eval(Book, Active, 0, 0);
        Val result;
        var own = Book.Culture;
        try
        {
            // Asked by a macro they speak English in every Excel: Text(1234.5, "0.00") is 1234.50, and "1,5" is no number.
            Book.Culture = CultureInfo.GetCultureInfo("en-US");
            result = eval.Run(new CallNode(f.Name, given) { Function = f }, true, scope);
        }
        finally
        {
            Book.Culture = own;
        }
        CheckGuard();
        if (eval.Unsupported)
        {
            throw new MacroRefusedException("macro.stop.unsupported");
        }
        return raises && result.IsSingle && result.Single.IsError ? throw new VbaError(1004) : FromVal(result, eval) is var made && raises && made is double && f.Name is "HEX2DEC" or "BIN2DEC" or "OCT2DEC" ? Convert.ToText(made) : made;
    }
}
