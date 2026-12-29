// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

public static partial class FunctionTable
{
    private static void AddLookup()
    {
        const FunctionCategory K = FunctionCategory.Lookup;
        const int Many = 255;

        Add("CHOOSE", "VÁLASZT", 2, Many, "v", K, null);
        Add("VLOOKUP", "FKERES", 3, 4, "vanb", K, (e, a) => Table(e, a, true));
        Add("HLOOKUP", "VKERES", 3, 4, "vanb", K, (e, a) => Table(e, a, false));
        Add("LOOKUP", "KERES", 2, 3, "vaa", K, (e, a) =>
        {
            if (Broken(a[1]) is { } broken)
            {
                return broken;
            }
            var (v, _) = e.ToList(a[1]);
            ArrayVal keys, results;
            if (Has(a, 2))
            {
                (keys, results) = (v, e.ToList(a[2]).Values);
            }
            else
            {
                // One block: searched along its longer side, the answer comes from the opposite edge.
                var across = v.Cols > v.Rows;
                var x = across ? v.Transpose() : v;
                keys = ArrayVal.Column([.. Enumerable.Range(0, x.Rows).Select(r => x[r, 0])]);
                results = ArrayVal.Column([.. Enumerable.Range(0, x.Rows).Select(r => x[r, x.Cols - 1])]);
            }
            var i = Find(e, a[0].Single, keys.Data, 1);
            return i < 0 ? ErrorCode.NA : i < results.Data.Length ? results.Data[i] : ErrorCode.NA;
        });
        Add("MATCH", "HOL.VAN", 2, 3, "van", K, (e, a) =>
        {
            if (Broken(a[1]) is { } broken)
            {
                return broken;
            }
            var (v, known) = e.ToList(a[1]);
            var type = Has(a, 2) ? N(a, 2) : a.Length > 2 ? 0 : 1;
            if (v.Rows > 1 && v.Cols > 1)
            {
                return ErrorCode.NA;
            }
            var i = type == 0 ? FindExact(e, a[0].Single, v.Data, known) : Find(e, a[0].Single, v.Data, type > 0 ? 1 : -1);
            return i < 0 ? ErrorCode.NA : i + 1.0;
        });
        Add("XMATCH", "XHOL.VAN", 2, 4, "vann", K, (e, a) =>
        {
            if (Broken(a[1]) is { } broken)
            {
                return broken;
            }
            var (v, known) = e.ToList(a[1]);
            if (v.Rows > 1 && v.Cols > 1 || !IsWayToFind(a, 2))
            {
                return ErrorCode.Value;
            }
            var i = FindX(e, a[0].Single, v.Data, I(a, 2), I(a, 3, 1), known);
            return i < 0 ? ErrorCode.NA : i + 1.0;
        });
        Add("XLOOKUP", "XKERES", 3, 6, "vaarnn", K, (e, a) =>
        {
            if ((Broken(a[1]) ?? Broken(a[2])) is { } broken)
            {
                return broken;
            }
            var (keys, known) = e.ToList(a[1]);
            var across = keys.Rows == 1 && keys.Cols > 1;
            if (keys.Rows > 1 && keys.Cols > 1 || !IsWayToFind(a, 4) || SizeOf(e, a[1]) is var (rows, cols) && SizeOf(e, a[2]) is var (rows2, cols2) && (rows, cols) != (1, 1) && (cols > 1 ? cols != cols2 : rows != rows2))
            {
                return ErrorCode.Value;
            }
            var i = FindX(e, a[0].Single, keys.Data, I(a, 4), I(a, 5, 1), known);
            if (i < 0)
            {
                return Has(a, 3) ? a[3] : ErrorCode.NA;
            }
            if (a[2].Ref is { IsSimple: true } r)
            {
                var x = r.Area;
                return across ? i < x.Cols ? new RefVal(r.Sheet, new Area(x.Row1, x.Col1 + i, x.Row2, x.Col1 + i)) : ErrorCode.Value
                    : i < x.Rows ? new RefVal(r.Sheet, new Area(x.Row1 + i, x.Col1, x.Row1 + i, x.Col2)) : ErrorCode.Value;
            }
            var results = e.ToArray(a[2]);
            if (i >= (across ? results.Cols : results.Rows))
            {
                return ErrorCode.Value;
            }
            if ((across ? results.Rows : results.Cols) == 1)
            {
                return results.Data[i];
            }
            return across ? ArrayVal.Column([.. Enumerable.Range(0, results.Rows).Select(k => results[k, i])]) : ArrayVal.Row([.. Enumerable.Range(0, results.Cols).Select(k => results[i, k])]);
        }, reference: true);
        Add("INDEX", "INDEX", 2, 4, "annn", K, (e, a) =>
        {
            int row = I(a, 1), col = I(a, 2);
            if (row < 0 || col < 0)
            {
                return ErrorCode.Value;
            }
            if (a[0].Ref is { } r)
            {
                var n = I(a, 3, 1);
                if (n < 1 || n > r.Areas.Count)
                {
                    return ErrorCode.Ref;
                }
                var (sheet, x) = r.Areas[n - 1];
                if (!Has(a, 2) && a.Length < 3 && x.Rows == 1)
                {
                    (row, col) = (1, row);
                }
                if (row > x.Rows || col > x.Cols || a.Length < 3 && row > 0 && x.Rows > 1 && x.Cols > 1)
                {
                    // One number does not say which cell of several columns; of a list it means the whole row all the same.
                    return ErrorCode.Ref;
                }
                return new RefVal(sheet, new Area(row == 0 ? x.Row1 : x.Row1 + row - 1, col == 0 ? x.Col1 : x.Col1 + col - 1, row == 0 ? x.Row2 : x.Row1 + row - 1, col == 0 ? x.Col2 : x.Col1 + col - 1));
            }
            var v = e.ToArray(a[0]);
            if (a.Length < 3 && v.Rows == 1)
            {
                (row, col) = (1, row);
            }
            if (row > v.Rows || col > v.Cols)
            {
                return ErrorCode.Ref;
            }
            if (row > 0 && col > 0)
            {
                return v[row - 1, col - 1];
            }
            return row > 0 ? ArrayVal.Row([.. Enumerable.Range(0, v.Cols).Select(c => v[row - 1, c])])
                : col > 0 ? ArrayVal.Column([.. Enumerable.Range(0, v.Rows).Select(k => v[k, col - 1])]) : v;
        }, reference: true);
        Add("OFFSET", "ELTOLÁS", 3, 5, "rnnnn", K, (e, a) =>
        {
            if (a[0].Ref is not { IsSimple: true } r)
            {
                return a[0].IsSingle && a[0].Single.IsError ? a[0] : ErrorCode.Value;
            }
            if (e.IsElsewhere(r))
            {
                return e.Keep();
            }
            int rows = I(a, 3, r.Area.Rows), cols = I(a, 4, r.Area.Cols);
            long row = r.Area.Row1 + (long)I(a, 1), col = r.Area.Col1 + (long)I(a, 2);
            if (rows == 0 || cols == 0)
            {
                return ErrorCode.Ref;
            }
            (row, rows) = rows < 0 ? (row + rows + 1, -rows) : (row, rows);
            (col, cols) = cols < 0 ? (col + cols + 1, -cols) : (col, cols);
            return row < 0 || col < 0 || row + rows > A1.MaxRows || col + cols > A1.MaxCols ? ErrorCode.Ref : new RefVal(r.Sheet, new Area((int)row, (int)col, (int)(row + rows - 1), (int)(col + cols - 1)));
        }, isVolatile: true, reference: true);
        Add("GETPIVOTDATA", "KIMUTATÁSADATOT.VESZ", 2, Many, "sr|sv", K, (e, a) =>
        {
            if (a[1].Ref is { } there && e.IsElsewhere(there))
            {
                return e.Keep();
            }
            if (a[1].Ref is not { IsSimple: true } at || at.Sheet.Pivots.At(at.Area.Row1, at.Area.Col1) is not { } table || a.Length % 2 != 0)
            {
                return ErrorCode.Ref;
            }
            try
            {
                return table.Understand().Layout.Find(a[0].Single.Text, [.. Enumerable.Range(1, (a.Length / 2) - 1).Select(i => (a[2 * i].Single.Text, a[(2 * i) + 1].Single))]) ?? ErrorCode.Ref;
            }
            catch (EditRefusedException)
            {
                // Such a table never changes here, so what Excel found in it is still right.
                return e.Keep();
            }
        }, isVolatile: true);
        Add("INDIRECT", "INDIREKT", 1, 2, "sb", K, (e, a) =>
        {
            var s = S(a, 0).Trim();
            if (!B(a, 1, true))
            {
                return R1C1(e, s) is { } x ? x : ErrorCode.Ref;
            }
            // Written in either language: the name of a sheet has no translation.
            if (!Parser.TryParse(s, FormulaSyntax.English, e.Row, e.Col, out var node))
            {
                return ErrorCode.Ref;
            }
            if (node is AreaNode { Sheet.Book: not null } or NameNode { Sheet.Book: not null })
            {
                // Another workbook cannot be reached like this, not in Excel either as long as it is shut; but what it gave last is no error.
                return e.Keep();
            }
            return node is AreaNode or NameNode or TableNode && e.Run(node, true) is { Ref: { } r } ? r : ErrorCode.Ref;
        }, isVolatile: true, reference: true);
        Add("ADDRESS", "CÍM", 2, 5, "nnnbs", K, (e, a) =>
        {
            int row = I(a, 0), col = I(a, 1), abs = I(a, 2, 1);
            if (row is < 1 or > A1.MaxRows || col is < 1 or > A1.MaxCols || abs is < 1 or > 4)
            {
                return ErrorCode.Value;
            }
            bool absRow = abs is 1 or 2, absCol = abs is 1 or 3;
            var (r, c) = e.Culture.TwoLetterISOLanguageName == "hu" ? ("S", "O") : ("R", "C");
            var cell = B(a, 3, true) ? (absCol ? "$" : "") + A1.Col(col - 1) + (absRow ? "$" : "") + row : r + (absRow ? $"{row}" : $"[{row}]") + c + (absCol ? $"{col}" : $"[{col}]");
            return Has(a, 4) ? Printer.SheetPrefix(new SheetSpec(S(a, 4))) + cell : cell;
        });
        Add("ROW", "SOR", 0, 1, "a", K, (e, a) => a.Length == 0 ? e.Row + 1.0 : a[0].Ref is not { IsSimple: true } r ? ErrorCode.Value
            : r.Area.Rows == 1 || !e.WantsArray ? r.Area.Row1 + 1.0 : ArrayVal.Column([.. Enumerable.Range(r.Area.Row1 + 1, Math.Min(r.Area.Rows, A1.MaxRows)).Select(i => (CellValue)(double)i)]));
        Add("COLUMN", "OSZLOP", 0, 1, "a", K, (e, a) => a.Length == 0 ? e.Col + 1.0 : a[0].Ref is not { IsSimple: true } r ? ErrorCode.Value
            : r.Area.Cols == 1 || !e.WantsArray ? r.Area.Col1 + 1.0 : ArrayVal.Row([.. Enumerable.Range(r.Area.Col1 + 1, r.Area.Cols).Select(i => (CellValue)(double)i)]));
        Add("ROWS", "SOROK", 1, 1, "a", K, (e, a) => a[0].Ref is { IsSimple: true } r ? r.Area.Rows : a[0].IsSingle && a[0].Single.IsError ? a[0] : (double)e.ToArray(a[0]).Rows);
        Add("COLUMNS", "OSZLOPOK", 1, 1, "a", K, (e, a) => a[0].Ref is { IsSimple: true } r ? r.Area.Cols : a[0].IsSingle && a[0].Single.IsError ? a[0] : (double)e.ToArray(a[0]).Cols);
        Add("AREAS", "TERÜLET", 1, 1, "r", K, (_, a) => a[0].Ref is { } r ? (double)r.Areas.Count : ErrorCode.Value);
        Add("HYPERLINK", "HIPERHIVATKOZÁS", 1, 2, "sv", K, (_, a) => Has(a, 1) ? a[1] : a[0]);
        Add("TRANSPOSE", "TRANSZPONÁLÁS", 1, 1, "a", K, (e, a) => e.ToArray(a[0]).Transpose(), array: true);
    }

    /// <summary>
    /// 0 in the place of an empty cell. Few functions do that: those that look something up or give lists leave empty what is empty, and only the cell
    /// that shows it says 0 (<see cref="Calculator"/>). So COUNT and AVERAGE do not take it for a number, and VLOOKUP(…)&amp;"" is an empty text.
    /// </summary>
    private static CellValue Filled(CellValue v) => v.IsEmpty ? 0.0 : v;

    private static ArrayVal Zeros(ArrayVal a)
    {
        for (var i = 0; i < a.Data.Length; i++)
        {
            a.Data[i] = Filled(a.Data[i]);
        }
        return a;
    }

    private static Val Table(Eval e, Val[] a, bool vertical)
    {
        if (Broken(a[1]) is { } broken)
        {
            return broken;
        }
        // Nothing found comes first; only then does it matter whether there is such a column.
        var index = I(a, 2);
        var near = a.Length < 4 || a[3].IsSingle && !a[3].Single.IsEmpty && a[3].Single.Bool;
        if (a[1].Ref is { IsSimple: true } r)
        {
            var x = r.Area;
            var (list, known) = e.ToList(new RefVal(r.Sheet, vertical ? x with { Col2 = x.Col1 } : x with { Row2 = x.Row1 }));
            var i = near ? Find(e, a[0].Single, list.Data, 1) : FindExact(e, a[0].Single, list.Data, known);
            return i < 0 ? ErrorCode.NA : index < 1 ? ErrorCode.Value : index > (vertical ? x.Cols : x.Rows) ? ErrorCode.Ref : vertical ? e.At(r.Sheet, x.Row1 + i, x.Col1 + index - 1) : e.At(r.Sheet, x.Row1 + index - 1, x.Col1 + i);
        }
        var t = e.ToArray(a[1]);
        if (a[1].IsSingle && a[1].Single.IsError)
        {
            return a[1];
        }
        t = vertical ? t : t.Transpose();
        var keys = ArrayVal.Column([.. Enumerable.Range(0, t.Rows).Select(k => t[k, 0])]);
        var at = near ? Find(e, a[0].Single, keys.Data, 1) : FindExact(e, a[0].Single, keys.Data, null);
        return at < 0 ? ErrorCode.NA : index < 1 ? ErrorCode.Value : index > t.Cols ? ErrorCode.Ref : t[at, index - 1];
    }

    /// <summary>How XLOOKUP and XMATCH may be told to compare (exact, next smaller, next larger, with wildcards, as a pattern) and to go through the list.</summary>
    private static bool IsWayToFind(Val[] a, int from) => I(a, from) is >= -1 and <= 3 and var how && I(a, from + 1, 1) is 1 or -1 or 2 or -2 && !(how >= 2 && Math.Abs(I(a, from + 1, 1)) == 2);

    /// <summary>The size as it stands in the formula: a whole column is a whole column, however few of its cells are filled.</summary>
    private static (int Rows, int Cols) SizeOf(Eval e, Val v) => v.Ref is { IsSimple: true } r ? (r.Area.Rows, r.Area.Cols) : e.ToArray(v) is var x ? (x.Rows, x.Cols) : default;

    /// <summary>The first item equal to the key; * and ? in a text stand for anything.</summary>
    private static int FindExact(Eval e, CellValue key, CellValue[] list, KnownRange? known)
    {
        if (key.IsEmpty)
        {
            key = 0.0;
        }
        var pattern = key.IsText && key.Text.IndexOfAny(['*', '?', '~']) >= 0;
        if (!pattern && (key.IsNumber || key.IsText) && known?.IsIndexed == true)
        {
            return key.IsNumber ? known.FirstNumber(key.Number) : known.FirstText(key.Text, e.Culture);
        }
        WorkGuard.Tick(list.Length / 2);
        if (key.IsText)
        {
            for (var i = 0; i < list.Length; i++)
            {
                if (list[i].IsText && (pattern ? Wildcard.IsMatch(list[i].Text, key.Text) : e.CompareText(list[i].Text, key.Text) == 0))
                {
                    return i;
                }
            }
            return -1;
        }
        for (var i = 0; i < list.Length; i++)
        {
            if (list[i].Kind == key.Kind && (key.IsNumber ? Eval.CompareNumbers(list[i].Number, key.Number) == 0 : list[i] == key))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// The last item not greater than the key (or, going down, not smaller) in a sorted list. Halving, as Excel does it,
    /// so an unsorted list gives the same answers; items of another kind are passed over.
    /// </summary>
    private static int Find(Eval e, CellValue key, CellValue[] list, int direction)
    {
        if (key.IsEmpty)
        {
            key = 0.0;
        }
        WorkGuard.Tick(32);
        if (direction < 0)
        {
            var best = -1;
            for (var i = 0; i < list.Length; i++)
            {
                if (list[i].Kind != key.Kind)
                {
                    continue;
                }
                var d = e.Compare(list[i], key);
                if (d < 0)
                {
                    break;
                }
                best = i;
                if (d == 0)
                {
                    break;
                }
            }
            return best;
        }
        int low = 0, high = list.Length - 1, found = -1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            // The nearest item of the same kind, first to the right, then to the left.
            var at = mid;
            while (at <= high && list[at].Kind != key.Kind)
            {
                at++;
            }
            if (at > high)
            {
                high = mid - 1;
                continue;
            }
            if (e.Compare(list[at], key) <= 0)
            {
                found = at;
                low = at + 1;
            }
            else
            {
                high = mid - 1;
            }
        }
        return found;
    }

    private static int FindX(Eval e, CellValue key, CellValue[] list, int mode, int direction, KnownRange? known = null)
    {
        if (mode != 3 && direction == 1 && (key.IsNumber || key.IsText) && !(mode == 2 && key.IsText) && known?.IsIndexed == true
            && (key.IsNumber ? known.FirstNumber(key.Number) : known.FirstText(key.Text, e.Culture)) is var first && (first >= 0 || mode is not (1 or -1)))
        {
            return first;
        }
        WorkGuard.Tick(list.Length / 2);
        if (key.IsEmpty)
        {
            // Unlike the older functions, these find empty cells.
            var i = Array.FindIndex(list, v => v.IsEmpty);
            return i;
        }
        var order = direction is -1 ? Enumerable.Range(0, list.Length).Reverse() : Enumerable.Range(0, list.Length);
        var best = -1;
        foreach (var i in order)
        {
            var v = list[i];
            if (v.Kind != key.Kind)
            {
                continue;
            }
            if (mode == 2 && key.IsText)
            {
                if (Wildcard.IsMatch(v.Text, key.Text))
                {
                    return i;
                }
                continue;
            }
            if (mode == 3 && key.IsText)
            {
                WorkGuard.Tick(1024);
                if (Expression([key], 0, false)?.IsMatch(v.Text) == true)
                {
                    return i;
                }
                continue;
            }
            var d = e.Compare(v, key);
            if (d == 0)
            {
                return i;
            }
            if (mode == -1 && d < 0 && (best < 0 || e.Compare(v, list[best]) > 0) || mode == 1 && d > 0 && (best < 0 || e.Compare(v, list[best]) < 0))
            {
                best = i;
            }
        }
        return best;
    }

    /// <summary>"R2C3", "R[-1]C" (in Hungarian "S2O3"), with a sheet in front if need be.</summary>
    private static RefVal? R1C1(Eval e, string s)
    {
        var sheet = e.Sheet;
        var mark = s.LastIndexOf('!');
        if (mark >= 0)
        {
            var name = s[..mark].Trim('\'').Replace("''", "'");
            if (e.Book.FindSheet(name) is not { } other)
            {
                return null;
            }
            sheet = other;
            s = s[(mark + 1)..];
        }
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^[RS](\[?-?\d{0,8}\]?)[CO](\[?-?\d{0,8}\]?)(?::[RS](\[?-?\d{0,8}\]?)[CO](\[?-?\d{0,8}\]?))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success)
        {
            return null;
        }
        int At(int group, int here) => m.Groups[group].Value is var t && t.Length == 0 ? here : t[0] == '[' ? here + int.Parse(t.Trim('[', ']'), System.Globalization.CultureInfo.InvariantCulture) : int.Parse(t, System.Globalization.CultureInfo.InvariantCulture) - 1;
        CellPos p = new(At(1, e.Row), At(2, e.Col)), q = m.Groups[3].Success ? new(At(3, e.Row), At(4, e.Col)) : p;
        return Math.Min(p.Row, q.Row) < 0 || Math.Min(p.Col, q.Col) < 0 || Math.Max(p.Row, q.Row) >= A1.MaxRows || Math.Max(p.Col, q.Col) >= A1.MaxCols ? null : new RefVal(sheet, Area.Between(p, q));
    }

    private static void AddInformation()
    {
        const FunctionCategory I2 = FunctionCategory.Information;

        Add("ISREF", "HIVATKOZÁS", 1, 1, "r", I2, null);
        Add("ISFORMULA", "KÉPLET", 1, 1, "r", I2, null);
        Add("FORMULATEXT", "KÉPLETSZÖVEG", 1, 1, "r", FunctionCategory.Lookup, null);
        Test("ISBLANK", "ÜRES", v => v.IsEmpty);
        Test("ISNUMBER", "SZÁM", v => v.IsNumber);
        Test("ISTEXT", "SZÖVEG.E", v => v.IsText);
        Test("ISNONTEXT", "NEM.SZÖVEG", v => !v.IsText);
        Test("ISLOGICAL", "LOGIKAI", v => v.IsBool);
        Test("ISERROR", "HIBÁS", v => v.IsError);
        Test("ISERR", "HIBA.E/HIBA", v => v.IsError && v.Error != ErrorCode.NA);
        Test("ISNA", "NINCS", v => v.IsError && v.Error == ErrorCode.NA);
        Add("ISEVEN", "PÁROSE", 1, 1, "n", I2, (_, a) => Math.Truncate(Math.Abs(N(a, 0))) % 2 == 0);
        Add("ISODD", "PÁRATLANE", 1, 1, "n", I2, (_, a) => Math.Truncate(Math.Abs(N(a, 0))) % 2 == 1);
        Add("NA", "HIÁNYZIK", 0, 0, "", I2, (_, _) => ErrorCode.NA);
        Add("N", "S", 1, 1, "v", I2, (_, a) => a[0].Single is var v && v.IsNumber || v.IsBool ? v.Number : 0.0);
        Add("ERROR.TYPE", "HIBA.TÍPUS", 1, 1, "!v", I2, (_, a) => a[0].Single is { IsError: true } v ? v.Error switch
        {
            ErrorCode.Null => 1.0,
            ErrorCode.Div0 => 2.0,
            ErrorCode.Value => 3.0,
            ErrorCode.Ref => 4.0,
            ErrorCode.Name => 5.0,
            ErrorCode.Num => 6.0,
            ErrorCode.NA => 7.0,
            ErrorCode.GettingData => 8.0,
            ErrorCode.Spill => 9.0,
            ErrorCode.Calc => 14.0,
            _ => 13.0,
        } : ErrorCode.NA);
        Add("TYPE", "TÍPUS", 1, 1, "!a", I2, (e, a) => a[0].Lambda is not null ? 128.0 : a[0].Array is not null || a[0].IsListed || a[0].Ref is { IsSingle: false } ? 64.0 : e.One(a[0]).Kind switch { ValueKind.Text => 2.0, ValueKind.Bool => 4.0, ValueKind.Error => 16.0, _ => 1.0 });
        Add("SHEET", "LAP", 0, 1, "r", I2, (e, a) =>
        {
            if (a.Length > 0 && a[0].Ref is { } there && e.IsElsewhere(there))
            {
                return ErrorCode.NA;
            }
            var s = a.Length == 0 ? e.Sheet : a[0].Ref is { } r ? r.Sheet : e.Book.FindSheet(e.ToText(a[0].Single).Text);
            return s is null ? ErrorCode.NA : e.Book.Sheets.IndexOf(s) + 1.0;
        });
        Add("SHEETS", "LAPOK", 0, 1, "r", I2, (e, a) => a.Length == 0 ? e.Book.Sheets.Count : a[0].Ref is { } r ? (double)r.Areas.Select(x => x.Sheet).Distinct().Count() : ErrorCode.Ref);
        Add("CELL", "CELLA", 1, 2, "sr", I2, (e, a) =>
        {
            if (a.Length > 1 && a[1].Ref is { } there && e.IsElsewhere(there))
            {
                return e.Keep();
            }
            var (sheet, row, col) = a.Length > 1 && a[1].Ref is { } r ? (r.Sheet, r.Area.Row1, r.Area.Col1) : (e.Sheet, e.Row, e.Col);
            switch (S(a, 0).ToLowerInvariant())
            {
                case "address" or "cím": return A1.AbsRange(Area.Of(row, col));
                case "row" or "sor": return row + 1.0;
                case "col" or "oszlop": return col + 1.0;
                case "contents" or "tartalom": return Filled(e.At(sheet, row, col));
                case "type" or "típus": return e.At(sheet, row, col).Kind switch { ValueKind.Empty => "b", ValueKind.Text => "l", _ => "v" };
                case "protect" or "védett": return e.Book.Styles[sheet.StyleAt(row, col)].Locked ? 1.0 : 0.0;
                case "width" or "széles": return Math.Max(0, Math.Round((((sheet.ColumnAt(col)?.Width ?? sheet.DefaultColWidth) * 7) - 5) / 7));
                default: return ErrorCode.Value;
            }
        }, isVolatile: true);

        static void Test(string name, string hungarian, Func<CellValue, bool> f) => Add(name, hungarian, 1, 1, "!v", FunctionCategory.Information, (_, a) => f(a[0].Single));
    }

    // ---- Arrays ----

    private static void AddArrays()
    {
        const FunctionCategory A = FunctionCategory.Array;
        const int Many = 255;

        Add("SEQUENCE", "SORSZÁMLISTA", 1, 4, "nnnn", A, (_, a) =>
        {
            int rows = I(a, 0, 1), cols = I(a, 1, 1);
            if (rows < 1 || cols < 1 || rows > A1.MaxRows || cols > A1.MaxCols)
            {
                return ErrorCode.Value;
            }
            var r = new ArrayVal(rows, cols);
            for (var i = 0; i < r.Data.Length; i++)
            {
                r.Data[i] = N(a, 2, 1) + i * N(a, 3, 1);
            }
            return r;
        }, array: true);
        Add("FILTER", "SZŰRŐ", 2, 3, "aar", A, (e, a) =>
        {
            var v = e.ToArray(a[0]);
            var test = e.ToArray(a[1]);
            if (FirstError(test.Data) is { } error)
            {
                return error;
            }
            if (Array.Exists(test.Data, x => x.IsText))
            {
                return ErrorCode.Value;
            }
            bool On(int i) => i < test.Data.Length && Eval.ToBool(test.Data[i]) is { IsBool: true, Bool: true };
            var full = a[1].Ref is { IsSimple: true } r ? r.Area : new Area(0, 0, test.Rows - 1, test.Cols - 1);
            var given = a[0].Ref is { IsSimple: true } g ? g.Area : new Area(0, 0, v.Rows - 1, v.Cols - 1);
            ArrayVal? result = null;
            if (full.IsSingle)
            {
                result = On(0) ? v : null;
            }
            else if (full.Cols == 1 && full.Rows == given.Rows)
            {
                var kept = Enumerable.Range(0, v.Rows).Where(On).ToList();
                result = kept.Count == 0 ? null : new ArrayVal(kept.Count, v.Cols, [.. kept.SelectMany(i => Enumerable.Range(0, v.Cols).Select(c => v[i, c]))]);
            }
            else if (full.Rows == 1 && full.Cols == given.Cols)
            {
                var kept = Enumerable.Range(0, v.Cols).Where(On).ToList();
                result = kept.Count == 0 ? null : new ArrayVal(v.Rows, kept.Count, [.. Enumerable.Range(0, v.Rows).SelectMany(i => kept.Select(c => v[i, c]))]);
            }
            else
            {
                return ErrorCode.Value;
            }
            return result is not null ? result : Has(a, 2) ? a[2].Array is null && a[2].Ref is null ? a[2] : Zeros(e.ToArray(a[2])) : ErrorCode.Calc;
        }, array: true);
        Add("SORT", "SORBA.RENDEZ", 1, 4, "arrb", A, (e, a) =>
        {
            var v = e.ToArray(a[0]);
            var across = B(a, 3, false);
            v = across ? v.Transpose() : v;
            var keys = Has(a, 1) ? e.ToArray(a[1]).Data.Select(x => (int)e.ToNumber(x).Number).ToArray() : [1];
            var orders = Has(a, 2) ? e.ToArray(a[2]).Data.Select(x => (int)e.ToNumber(x).Number).ToArray() : [1];
            if (keys.Any(k => k < 1 || k > v.Cols) || orders.Any(o => o is not (1 or -1)) || orders.Length > keys.Length)
            {
                return ErrorCode.Value;
            }
            var sorted = Enumerable.Range(0, v.Rows).Order(Comparer<int>.Create((x, y) =>
            {
                for (var i = 0; i < keys.Length; i++)
                {
                    var d = ListOrder(e, v[x, keys[i] - 1], v[y, keys[i] - 1], orders[Math.Min(i, orders.Length - 1)] < 0);
                    if (d != 0)
                    {
                        return d;
                    }
                }
                return x.CompareTo(y);
            })).ToList();
            var result = new ArrayVal(v.Rows, v.Cols, [.. sorted.SelectMany(r => Enumerable.Range(0, v.Cols).Select(c => v[r, c]))]);
            return across ? result.Transpose() : result;
        }, array: true);
        Add("SORTBY", "RENDEZÉS.ALAP.SZERINT", 2, Many, "a|an", A, (e, a) =>
        {
            var v = e.ToArray(a[0]);
            var keys = new List<(CellValue[] Values, bool Down)>();
            var across = false;
            for (var i = 1; i < a.Length; i += 2)
            {
                var k = e.ToArray(a[i]);
                across = k.Rows == 1 && k.Cols > 1;
                if (k.Data.Length != (across ? v.Cols : v.Rows))
                {
                    return ErrorCode.Value;
                }
                keys.Add((k.Data, I(a, i + 1, 1) < 0));
            }
            v = across ? v.Transpose() : v;
            var sorted = Enumerable.Range(0, v.Rows).Order(Comparer<int>.Create((x, y) =>
            {
                foreach (var (values, down) in keys)
                {
                    var d = ListOrder(e, values[x], values[y], down);
                    if (d != 0)
                    {
                        return d;
                    }
                }
                return x.CompareTo(y);
            })).ToList();
            var result = new ArrayVal(v.Rows, v.Cols, [.. sorted.SelectMany(r => Enumerable.Range(0, v.Cols).Select(c => v[r, c]))]);
            return across ? result.Transpose() : result;
        }, array: true);
        Add("UNIQUE", "EGYEDI", 1, 3, "abb", A, (e, a) =>
        {
            var v = e.ToArray(a[0]);
            var across = B(a, 1, false);
            v = across ? v.Transpose() : v;
            var groups = RowsOf(v).GroupBy(r => string.Join((char)1, r.Select(x => (char)('0' + (int)x.Kind) + Upper(e, x.ToString())))).ToList();
            var kept = (B(a, 2, false) ? groups.Where(g => g.Count() == 1) : groups).Select(g => g.First()).ToList();
            if (kept.Count == 0)
            {
                return ErrorCode.Calc;
            }
            var result = new ArrayVal(kept.Count, v.Cols, [.. kept.SelectMany(r => r)]);
            return across ? result.Transpose() : result;
        }, array: true);
        Add("VSTACK", "FÜGG.HALMOZÁS", 1, Many, "a", A, (e, a) => WrongAlone(a) ?? Functions(e, a, false) ?? Stack([.. a.Select(e.ToArray)]), array: true);
        Add("HSTACK", "VÍZSZ.HALMOZÁS", 1, Many, "a", A, (e, a) => WrongAlone(a) ?? Functions(e, a, true) ?? Stack([.. a.Select(x => e.ToArray(x).Transpose())]).Transpose(), array: true);
        Add("TAKE", "ÁTHELYEZ", 2, 3, "ann", A, (e, a) => Cut(e, a, true), reference: true, array: true);
        Add("DROP", "ELTÁVOLÍT", 2, 3, "ann", A, (e, a) => Cut(e, a, false), reference: true, array: true);
        Add("CHOOSEROWS", "SORVÁLASZTÁS", 2, Many, "a|a", A, (e, a) => Chosen(e, e.ToArray(a[0]), a) ?? ErrorCode.Value, array: true);
        Add("CHOOSECOLS", "OSZLOPVÁLASZTÁS", 2, Many, "a|a", A, (e, a) => Chosen(e, e.ToArray(a[0]).Transpose(), a) is { Array: var x } v ? x is null ? v : x.Transpose() : ErrorCode.Value, array: true);
        Add("EXPAND", "KITERJESZT", 2, 4, "annv", A, (e, a) =>
        {
            if (a.Length > 3 && !a[3].IsSingle)
            {
                return ErrorCode.Value;
            }
            var v = e.ToArray(a[0]);
            int rows = I(a, 1, v.Rows), cols = I(a, 2, v.Cols);
            if (rows < v.Rows || cols < v.Cols)
            {
                return ErrorCode.Value;
            }
            var r = new ArrayVal(rows, cols);
            for (var i = 0; i < rows; i++)
            {
                for (var j = 0; j < cols; j++)
                {
                    r[i, j] = i < v.Rows && j < v.Cols ? v[i, j] : Pad(a, 3);
                }
            }
            return r;
        }, array: true);
        Add("TOCOL", "OSZLOPHOZ", 1, 3, "anb", A, (e, a) => Line(e, a) is { Count: > 0 } l ? ArrayVal.Column(l) : ErrorCode.Calc, array: true);
        Add("TOROW", "SORHOZ", 1, 3, "anb", A, (e, a) => Line(e, a) is { Count: > 0 } l ? ArrayVal.Row(l) : ErrorCode.Calc, array: true);
        Add("WRAPROWS", "SORTÖRDELÉS", 2, 3, "anv", A, (e, a) => Wrap(e.ToArray(a[0]), I(a, 1), Pad(a, 2)) is { } r ? r : ErrorCode.Num, array: true);
        Add("WRAPCOLS", "OSZLOPTÖRDELÉS", 2, 3, "anv", A, (e, a) => Wrap(e.ToArray(a[0]), I(a, 1), Pad(a, 2)) is { } r ? r.Transpose() : ErrorCode.Num, array: true);
    }

    /// <summary>What fills up a result that is too short; an empty cell will do, too, and stays one.</summary>
    private static CellValue Pad(Val[] a, int i) => i < a.Length && a[i].IsSingle ? a[i].Single : ErrorCode.NA;

    /// <summary>Empty cells always come last, whichever way the sorting goes.</summary>
    internal static int SortOrder(Eval e, CellValue a, CellValue b, bool down)
    {
        if (a.IsEmpty || b.IsEmpty)
        {
            return a.IsEmpty == b.IsEmpty ? 0 : a.IsEmpty ? 1 : -1;
        }
        var d = a.IsError && b.IsError ? 0 : e.Compare(a, b);
        return down ? -d : d;
    }

    /// <summary>As SORT and its relatives do it: errors have an order of their own there, unlike in the cells.</summary>
    internal static int ListOrder(Eval e, CellValue a, CellValue b, bool down) => a.IsError && b.IsError ? down ? b.Error.CompareTo(a.Error) : a.Error.CompareTo(b.Error) : SortOrder(e, a, b, down);

    /// <summary>An error that stands there by itself, neither in a cell nor in a list.</summary>
    private static Val? WrongAlone(Val[] a) => Array.Find(a, x => x is { IsSingle: true, IsListed: false, Single.IsError: true }) is { Single.IsError: true } wrong ? wrong : default(Val?);

    /// <summary>The same with functions among what is put together; null when there is none.</summary>
    private static Val? Functions(Eval e, Val[] a, bool across)
    {
        if (!Array.Exists(a, x => x.Lambda is not null || x.Functions is not null))
        {
            return null;
        }
        FunctionTableVal Table(Val v)
        {
            if (v.Functions is { } known)
            {
                return known;
            }
            var values = v.Lambda is null ? e.ToArray(v) : new ArrayVal(1, 1);
            var t = new FunctionTableVal(values.Rows, values.Cols);
            for (var i = 0; i < values.Data.Length; i++)
            {
                t[i / t.Cols, i % t.Cols] = (v.Lambda, values.Data[i]);
            }
            return t;
        }
        var parts = a.Select(Table).ToList();
        var (rows, cols) = across ? (parts.Max(p => p.Rows), parts.Sum(p => (long)p.Cols)) : (parts.Sum(p => p.Rows), parts.Max(p => (long)p.Cols));
        if ((long)rows * cols > 10_000)
        {
            return ErrorCode.Value;
        }
        var all = new FunctionTableVal(rows, (int)cols);
        var at = 0;
        foreach (var p in parts)
        {
            for (var r = 0; r < p.Rows; r++)
            {
                for (var c = 0; c < p.Cols; c++)
                {
                    all[across ? r : at + r, across ? at + c : c] = p[r, c];
                }
            }
            at += across ? p.Cols : p.Rows;
        }
        return new Val(all);
    }

    private static ArrayVal Stack(List<ArrayVal> parts)
    {
        var r = new ArrayVal(parts.Sum(p => p.Rows), parts.Max(p => p.Cols));
        Array.Fill(r.Data, ErrorCode.NA);
        var at = 0;
        foreach (var p in parts)
        {
            for (var i = 0; i < p.Rows; i++)
            {
                for (var j = 0; j < p.Cols; j++)
                {
                    r[at + i, j] = p[i, j];
                }
            }
            at += p.Rows;
        }
        return r;
    }

    private static Val Cut(Eval e, Val[] a, bool take)
    {
        var (rows, cols) = (Has(a, 1) ? I(a, 1) : (int?)null, Has(a, 2) ? I(a, 2) : (int?)null);
        (int From, int Count) Part(int? n, int all)
        {
            if (n is not { } k)
            {
                return (0, all);
            }
            if (take)
            {
                return k >= 0 ? (0, Math.Min(k, all)) : (Math.Max(0, all + k), Math.Min(-k, all));
            }
            return k >= 0 ? (Math.Min(k, all), Math.Max(0, all - k)) : (0, Math.Max(0, all + k));
        }
        var (allRows, allCols) = SizeOf(e, a[0]);
        var (r0, rn) = Part(rows, allRows);
        var (c0, cn) = Part(cols, allCols);
        if (rn == 0 || cn == 0)
        {
            return ErrorCode.Calc;
        }
        if (a[0].Ref is { IsSimple: true } cells)
        {
            // Cells stay cells: COUNTIF(DROP(A1:A9,1),…) works, and an empty one is still empty.
            var (row, col) = (cells.Area.Row1 + r0, cells.Area.Col1 + c0);
            return new RefVal(cells.Sheet, new Area(row, col, row + rn - 1, col + cn - 1));
        }
        var v = e.ToArray(a[0]);
        return new ArrayVal(rn, cn, [.. Enumerable.Range(r0, rn).SelectMany(r => Enumerable.Range(c0, cn).Select(c => v[r, c]))]);
    }

    private static Val? Chosen(Eval e, ArrayVal v, Val[] a)
    {
        var rows = new List<int>();
        foreach (var x in a.Skip(1).SelectMany(y => e.ToArray(y).Data))
        {
            var n = (int)e.ToNumber(x).Number;
            if (n == 0 || Math.Abs(n) > v.Rows)
            {
                return null;
            }
            rows.Add(n > 0 ? n - 1 : v.Rows + n);
        }
        return new ArrayVal(rows.Count, v.Cols, [.. rows.SelectMany(r => Enumerable.Range(0, v.Cols).Select(c => v[r, c]))]);
    }

    private static List<CellValue> Line(Eval e, Val[] a)
    {
        var v = e.ToArray(a[0]);
        v = B(a, 2, false) ? v.Transpose() : v;
        var skip = I(a, 1);
        return [.. v.Data.Where(x => !((skip & 1) == 1 && x.IsEmpty) && !((skip & 2) == 2 && x.IsError))];
    }

    private static ArrayVal? Wrap(ArrayVal v, int n, CellValue pad)
    {
        if (n < 1 || v.Rows > 1 && v.Cols > 1)
        {
            return null;
        }
        var r = new ArrayVal((v.Data.Length + n - 1) / n, Math.Min(n, v.Data.Length));
        Array.Fill(r.Data, pad);
        for (var i = 0; i < v.Data.Length; i++)
        {
            r.Data[i] = v.Data[i];
        }
        return r;
    }
}
