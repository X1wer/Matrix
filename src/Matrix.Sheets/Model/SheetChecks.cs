// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

/// <summary>One line of a list to choose from.</summary>
/// <param name="Text">As it is shown.</param>
/// <param name="Value">What gets into the cell.</param>
/// <param name="Format">The number format of the cell it comes from; null for none in particular.</param>
public sealed record Choice(string Text, CellValue Value, string? Format);

/// <summary>The choices of a cell, with a quick way to find one.</summary>
public sealed class Choices
{
    /// <summary>More than this cannot be looked through by anyone; the rest is still let through when typed.</summary>
    public const int MaxShown = 20_000;

    private readonly Dictionary<string, Choice> _texts = new(StringComparer.OrdinalIgnoreCase);
    private readonly SortedList<double, Choice> _numbers = [];

    internal Choices(IEnumerable<Choice> items)
    {
        var shown = new List<Choice>();
        var numbers = new Dictionary<double, Choice>();
        foreach (var c in items)
        {
            // The same thing twice would only be puzzling.
            if (_texts.TryAdd(c.Text.Trim(), c) && shown.Count < MaxShown)
            {
                shown.Add(c);
            }
            if (c.Value.IsNumber)
            {
                numbers.TryAdd(c.Value.Number, c);
            }
            else if (c.Value.IsText)
            {
                _texts.TryAdd(c.Value.Text.Trim(), c);
            }
        }
        _numbers = new SortedList<double, Choice>(numbers);
        Shown = shown;
    }

    public IReadOnlyList<Choice> Shown { get; }

    /// <summary>The choice a value is; the case of letters does not matter.</summary>
    public Choice? Find(CellValue value)
    {
        if (value.IsText)
        {
            return _texts.GetValueOrDefault(value.Text.Trim());
        }
        if (value.IsBool)
        {
            return _texts.Values.FirstOrDefault(c => c.Value.IsBool && c.Value.Bool == value.Bool);
        }
        if (!value.IsNumber || _numbers.Count == 0)
        {
            return null;
        }
        if (_numbers.TryGetValue(value.Number, out var same))
        {
            return same;
        }
        // 0.1+0.2 is 0.3: the neighbours in the order are compared as everywhere else.
        int lo = 0, hi = _numbers.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (_numbers.Keys[mid] < value.Number)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        return lo < _numbers.Count && Eval.CompareNumbers(_numbers.Keys[lo], value.Number) == 0 ? _numbers.Values[lo]
            : lo > 0 && Eval.CompareNumbers(_numbers.Keys[lo - 1], value.Number) == 0 ? _numbers.Values[lo - 1] : null;
    }
}

/// <summary>
/// The checks of a sheet: what may be typed where, and which cells hold something else. Lists are read from their cells
/// once and kept until the workbook changes.
/// </summary>
public sealed class SheetChecks
{
    private readonly Sheet _sheet;
    private readonly Dictionary<CellCheck, Choices?> _own = [];
    private readonly Dictionary<(Sheet, Area), Choices> _ranges = [];
    private readonly Dictionary<long, bool> _wrong = [];
    private (int Version, int Times, DateTime Day) _state;

    internal SheetChecks(Sheet sheet)
    {
        _sheet = sheet;
        Xml = sheet.Xml;
        All = CellCheck.Read(sheet.Xml);
    }

    /// <summary>What the checks were read from; when the sheet has another one, they are read again.</summary>
    internal XElement Xml { get; }

    public IReadOnlyList<CellCheck> All { get; }

    public bool IsEmpty => All.Count == 0;

    /// <summary>The check of a cell; of a merged one that of its first cell.</summary>
    public CellCheck? At(int row, int col)
    {
        if (All.Count == 0)
        {
            return null;
        }
        if (_sheet.MergeAt(row, col) is { } m)
        {
            (row, col) = (m.Row1, m.Col1);
        }
        foreach (var c in All)
        {
            if (c.Covers(row, col))
            {
                return c;
            }
        }
        return null;
    }

    /// <summary>What can be chosen in a cell; null when it has no list, or the list cannot be worked out.</summary>
    public Choices? ChoicesAt(int row, int col)
    {
        if (At(row, col) is not { Kind: CheckKind.List } check)
        {
            return null;
        }
        if (_sheet.MergeAt(row, col) is { } m)
        {
            (row, col) = (m.Row1, m.Col1);
        }
        return ChoicesOf(check, row, col);
    }

    private void Refresh()
    {
        var state = (_sheet.Book.Calculator.Version, _sheet.Book.RuleTimes.Version, _sheet.Book.Now().Date);
        if (state != _state)
        {
            _state = state;
            _own.Clear();
            _ranges.Clear();
            _wrong.Clear();
        }
    }

    private Choices? ChoicesOf(CellCheck check, int row, int col)
    {
        Refresh();
        if (check.Items is { } items)
        {
            if (!_own.TryGetValue(check, out var known))
            {
                var book = _sheet.Book;
                _own[check] = known = new Choices(items.Select(i => InputParser.Parse(i, book.Culture, book.Date1904, book.Now()) is var p && p.Quoted ? new Choice(p.Value.Text, p.Value, null) : new Choice(i, p.Value, p.Format)));
            }
            return known;
        }
        if (check.Tree(0) is not { } tree || Run(check.Formulas[0], tree, row, col) is not { } v || v.Lambda is not null)
        {
            return null;
        }
        if (v.Ref is { } r)
        {
            if (!r.IsSimple)
            {
                return new Choices(r.Areas.SelectMany(a => Cells(a.Sheet, a.Area)));
            }
            if (!_ranges.TryGetValue((r.Sheet, r.Area), out var known))
            {
                if (_ranges.Count > 1000)
                {
                    _ranges.Clear();
                }
                _ranges[(r.Sheet, r.Area)] = known = new Choices(Cells(r.Sheet, r.Area));
            }
            return known;
        }
        if (v.IsSingle && v.Single.IsError)
        {
            return null;
        }
        var values = v.IsSingle ? [v.Single] : v.Array!.Data;
        return new Choices(values.Where(x => !x.IsEmpty && !x.IsError).Select(x => new Choice(NumberFormat.For("General").Format(x, _sheet.Book.Culture).Text, x, null)));
    }

    /// <summary>The filled cells of a range as choices; empty ones and errors are nothing to choose.</summary>
    private static IEnumerable<Choice> Cells(Sheet sheet, Area area)
    {
        var book = sheet.Book;
        foreach (var (row, col, value) in book.Calculator.ValuesIn(sheet, Eval.Trim(sheet, area)))
        {
            if (value.IsEmpty || value.IsError || value.IsText && string.IsNullOrWhiteSpace(value.Text))
            {
                continue;
            }
            var code = book.Styles[sheet.StyleAt(row, col)].Format;
            var format = NumberFormat.For(code);
            yield return new Choice(format.Format(value, book.Culture, book.Date1904).Text.Trim() is { Length: > 0 } shown ? shown : NumberFormat.For("General").Format(value, book.Culture).Text, value, format.IsGeneral || format.IsText ? null : code);
        }
    }

    /// <summary>Its formulas take too long, so it stops nobody (<see cref="RuleTimes"/>).</summary>
    public bool IsSlow(CellCheck check) => _sheet.Book.RuleTimes.IsSlow(check.Formulas);

    /// <summary>The result of a formula; null when this program cannot work it out, or not in time.</summary>
    private Val? Run(string formula, Node tree, int row, int col)
    {
        try
        {
            return _sheet.Book.RuleTimes.TryRun(formula, () =>
            {
                var eval = new Eval(_sheet.Book, _sheet, row, col);
                var v = eval.Run(tree, true);
                return eval.Unsupported ? (Val?)null : v;
            }, out var found) ? found : null;
        }
        catch (Exception e) when (e is InsufficientExecutionStackException or FormulaLimitException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether a value stands among the cells the list of a cell is taken from. After every edit the choices would be put together
    /// anew, with thousands of them in their formats; mostly it is enough to look for one. False only means that it was not found this way.
    /// </summary>
    internal bool IsThere(CellCheck check, int row, int col, CellValue value, StringComparison how)
    {
        if (check is not { Kind: CheckKind.List, Items: null, IsKnown: true } || check.Tree(0) is not AreaNode source || !(value.IsText || value.IsNumber))
        {
            return false;
        }
        Refresh();
        if (_sheet.MergeAt(row, col) is { } m)
        {
            (row, col) = (m.Row1, m.Col1);
        }
        if (Run(check.Formulas[0], source, row, col) is not { Ref: { IsSimple: true } r } || _ranges.ContainsKey((r.Sheet, r.Area)))
        {
            return false;
        }
        var text = value.IsText ? value.Text.Trim() : "";
        return (value.IsNumber || text.Length > 0) && _sheet.Book.Calculator.ValuesIn(r.Sheet, Eval.Trim(r.Sheet, r.Area))
            .Any(c => value.IsNumber ? c.Value.IsNumber && c.Value.Number == value.Number : c.Value.IsText && c.Value.Text.AsSpan().Trim().Equals(text, how));
    }

    // ---- Whether a value suits ----

    /// <summary>
    /// Whether what a cell holds suits its check. An empty cell does, and so does everything where the check cannot be
    /// worked out (its list has been deleted or is empty, say): a broken check must not keep anybody from working.
    /// </summary>
    public bool Suits(CellCheck check, int row, int col)
    {
        if (IsThere(check, row, col, _sheet.ValueAt(row, col), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        var value = _sheet.ValueAt(row, col);
        if (value.IsEmpty || value.IsText && value.Text.Length == 0 || check.Kind == CheckKind.Any || !check.IsKnown)
        {
            return true;
        }
        switch (check.Kind)
        {
            case CheckKind.List:
                return ChoicesOf(check, row, col) is not { Shown.Count: > 0 } choices || choices.Find(value) is not null;
            case CheckKind.Formula:
            {
                var tree = check.Tree(0)!;
                if (check.AllowsBlank && LooksAtBlank(tree, row, col))
                {
                    return true;
                }
                return Run(check.Formulas[0], tree, row, col) is not { } v || First(v, row, col) is var one && Eval.ToBool(one) is { IsBool: true, Bool: true };
            }
        }
        double number;
        if (check.Kind == CheckKind.Length)
        {
            if (value.IsError)
            {
                return false;
            }
            number = new Eval(_sheet.Book, _sheet, row, col).ToText(value).Text.Length;
        }
        else if (!value.IsNumber || check.Kind == CheckKind.Whole && Eval.CompareNumbers(value.Number, Math.Round(value.Number)) != 0 || check.Kind is CheckKind.Date or CheckKind.Time && value.Number < 0)
        {
            return false;
        }
        else
        {
            number = value.Number;
        }
        if (LimitAt(check, 0, row, col) is not { } first)
        {
            return true;
        }
        var d = Eval.CompareNumbers(number, first);
        switch (check.Comparison)
        {
            case Comparison.Greater: return d > 0;
            case Comparison.AtLeast: return d >= 0;
            case Comparison.Less: return d < 0;
            case Comparison.AtMost: return d <= 0;
            case Comparison.Equal: return d == 0;
            case Comparison.NotEqual: return d != 0;
        }
        if (LimitAt(check, 1, row, col) is not { } second)
        {
            return true;
        }
        if (first > second)
        {
            (first, second) = (second, first);
        }
        return (Eval.CompareNumbers(number, first) >= 0 && Eval.CompareNumbers(number, second) <= 0) == (check.Comparison == Comparison.Between);
    }

    /// <summary>A limit of a check worked out for one of its cells; null when there is nothing to compare with.</summary>
    public double? LimitAt(CellCheck check, int index, int row, int col)
    {
        if (check.Tree(index) is not { } tree || Run(check.Formulas[index], tree, row, col) is not { } v || First(v, row, col) is not { IsError: false } one || one.IsEmpty && check.AllowsBlank)
        {
            return null;
        }
        return new Eval(_sheet.Book, _sheet, row, col).ToNumber(one) is { IsNumber: true } n ? n.Number : null;
    }

    private CellValue First(Val v, int row, int col) => v.IsSingle ? v.Single : v.Lambda is not null ? ErrorCode.Value : new Eval(_sheet.Book, _sheet, row, col).ToArray(v)[0, 0];

    /// <summary>A cell that a formula names is empty: then Excel lets everything through ("ignore blank").</summary>
    private bool LooksAtBlank(Node tree, int row, int col) => Rewriter.Any(tree, n => n is AreaNode { Shape: AreaShape.Cell } a && a.At(row, col) is { } at && !at.Contains(row, col)
        && (a.Sheet is null ? _sheet : a.Sheet.Book is null ? _sheet.Book.FindSheet(a.Sheet.Name) : null) is { } sheet && sheet.ValueAt(at.Row1, at.Col1).IsEmpty);

    /// <summary>The cell holds something its check would not let in.</summary>
    public bool IsWrong(int row, int col)
    {
        if (All.Count == 0)
        {
            return false;
        }
        Refresh();
        var key = Sheet.Key(row, col);
        if (_wrong.TryGetValue(key, out var known))
        {
            return known;
        }
        if (_wrong.Count > 200_000)
        {
            _wrong.Clear();
        }
        return _wrong[key] = At(row, col) is { } check && !Suits(check, row, col);
    }

    /// <summary>The cells that hold something their checks would not let in, row by row; the first ones of very many.</summary>
    public List<CellPos> Wrong(int limit = 1000)
    {
        var found = new SortedSet<long>();
        foreach (var a in All.Where(c => c.Kind != CheckKind.Any && c.IsKnown).SelectMany(c => c.Areas))
        {
            var here = 0;
            foreach (var (row, col, _) in _sheet.Book.Calculator.ValuesIn(_sheet, Eval.Trim(_sheet, a)))
            {
                if (IsWrong(row, col) && found.Add(Sheet.Key(row, col)) && ++here >= limit)
                {
                    break;
                }
            }
        }
        return [.. found.Take(limit).Select(k => new CellPos((int)(k >> 14), (int)(k & 16383)))];
    }
}
