// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What was typed does not suit the check of its cell; nothing has changed.</summary>
public sealed class CheckFailedException(Sheet sheet, CellCheck check, CellPos at) : Exception("does not suit the check")
{
    public Sheet Sheet { get; } = sheet;

    public CellCheck Check { get; } = check;

    public CellPos At { get; } = at;
}

/// <summary>A check as the user gives it: limits are written as they would be typed into a cell.</summary>
public sealed record CheckDraft(CheckKind Kind)
{
    /// <summary>Null: any number, date or time will do.</summary>
    public Comparison? Comparison { get; init; }

    /// <summary>The limit, or the formula; for a list the cells it comes from ("" when it is written out).</summary>
    public string First { get; init; } = "";

    public string Second { get; init; } = "";

    /// <summary>The choices written out.</summary>
    public IReadOnlyList<string> Items { get; init; } = [];

    public CheckLevel Level { get; init; }

    public bool IsEnforced { get; init; } = true;

    public bool HasArrow { get; init; } = true;

    public bool AllowsBlank { get; init; } = true;

    public string PromptTitle { get; init; } = "";

    /// <summary>Shown beside the cell while it is selected.</summary>
    public string Prompt { get; init; } = "";

    public string ProblemTitle { get; init; } = "";

    /// <summary>Said when something else is typed; "" for the program's own words.</summary>
    public string Problem { get; init; } = "";

    public bool Equals(CheckDraft? other) => other is not null && (Kind, Comparison, First, Second, Level, IsEnforced, HasArrow, AllowsBlank) == (other.Kind, other.Comparison, other.First, other.Second, other.Level, other.IsEnforced, other.HasArrow, other.AllowsBlank)
        && (PromptTitle, Prompt, ProblemTitle, Problem) == (other.PromptTitle, other.Prompt, other.ProblemTitle, other.Problem) && Items.SequenceEqual(other.Items);

    public override int GetHashCode() => HashCode.Combine(Kind, Comparison, First, Second, Items.Count, Problem, Prompt);
}

public sealed partial class Editor
{
    /// <summary>How long the texts of a check may be; Excel takes a file with longer ones for damaged.</summary>
    public const int MaxCheckTitle = 32, MaxCheckText = 255;

    // ---- Making and changing ----

    /// <summary>Says what may be typed into some cells; it takes the place of what was said about them before.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="old">The check to be changed; its other cells lose it.</param>
    /// <param name="areas">The cells.</param>
    /// <param name="draft">What may be typed.</param>
    public void SetCheck(Sheet sheet, CellCheck? old, IReadOnlyList<Area> areas, CheckDraft draft)
    {
        using var note = Note(sheet, areas, () => new CheckStep(draft, old?.Areas[0]));
        foreach (var a in areas.Concat(old?.Areas ?? []))
        {
            CheckCells(sheet, a, false);
        }
        var check = Write(sheet, draft, FormatRule.OriginOf(areas), old);
        Do("undo.check", sheet, areas[0], () =>
        {
            var edit = new CheckEdit(Book, sheet);
            if (old is not null)
            {
                edit.Remove(IndexOf(sheet, old));
            }
            edit.Put(check, areas);
            edit.Save();
        });
    }

    /// <summary>Anything may be typed again into the cells of a check.</summary>
    public void RemoveCheck(Sheet sheet, CellCheck check)
    {
        using var note = Note(sheet, check.Areas, () => new DeleteCheckStep());
        CheckCells(sheet, check.Areas[0], false);
        Do("undo.checkDelete", sheet, check.Areas[0], () =>
        {
            var edit = new CheckEdit(Book, sheet);
            edit.Remove(IndexOf(sheet, check));
            edit.Save();
        });
    }

    private static int IndexOf(Sheet sheet, CellCheck check)
    {
        for (var i = 0; i < sheet.Checks.All.Count; i++)
        {
            if (sheet.Checks.All[i].IsSame(check))
            {
                return i;
            }
        }
        throw new ArgumentException("not a check of this sheet", nameof(check));
    }

    private XElement Write(Sheet sheet, CheckDraft d, CellPos at, CellCheck? old)
    {
        var before = old is null ? null : Draft(sheet, old);
        var (type, first, second) = d.Kind switch
        {
            CheckKind.Any => (null, null, null),
            CheckKind.List => ("list", d.First.Trim().Length > 0 ? Kept(0) ?? ListSource(sheet, d.First.Trim(), at) : ListItems(d.Items), null),
            CheckKind.Whole => Limits("whole"),
            CheckKind.Number => Limits("decimal"),
            CheckKind.Date => Limits("date"),
            CheckKind.Time => Limits("time"),
            CheckKind.Length => Limits("textLength"),
            CheckKind.Formula => ("custom", Kept(0) ?? Printer.Print(ReadFormula(sheet, d.First.Trim() is { Length: > 1 } f ? f[0] == '=' ? f : "=" + f : throw new EditRefusedException("refused.checkFormulaEmpty"), at, "refused.checkFormula"), FormulaSyntax.InFile, at.Row, at.Col), null),
            _ => throw new ArgumentException(d.Kind.ToString(), nameof(d)),
        };
        foreach (var text in new[] { first, second })
        {
            // A misspelt function would keep everything out.
            if (text is not null && Parser.TryParse(text, FormulaSyntax.InFile, at.Row, at.Col, out var tree) && tree is not null)
            {
                Rewriter.Any(tree, n => n is CallNode { Function: null } c && Book.FindName(c.Name, sheet) is null ? throw new EditRefusedException("refused.checkUnknown", c.Name) : false);
            }
        }
        var compared = type is not (null or "list" or "custom");
        var n = sheet.N;
        XAttribute? Text(string name, string text, int longest)
        {
            text = text.Trim();
            return text.Length == 0 ? null : text.Length > longest ? throw new EditRefusedException("refused.checkText", longest) : new XAttribute(name, text);
        }
        return new XElement(n + "dataValidation",
            type is null ? null : new XAttribute("type", type),
            d.Level == CheckLevel.Stop ? null : new XAttribute("errorStyle", d.Level == CheckLevel.Ask ? "warning" : "information"),
            compared && d.Comparison != Comparison.Between ? new XAttribute("operator", Comparisons[d.Comparison ?? Comparison.AtLeast].Name) : null,
            d.AllowsBlank ? new XAttribute("allowBlank", 1) : null,
            d.Kind == CheckKind.List && !d.HasArrow ? new XAttribute("showDropDown", 1) : null,
            new XAttribute("showInputMessage", 1),
            d.IsEnforced ? new XAttribute("showErrorMessage", 1) : null,
            Text("errorTitle", d.ProblemTitle, MaxCheckTitle), Text("error", d.Problem, MaxCheckText), Text("promptTitle", d.PromptTitle, MaxCheckTitle), Text("prompt", d.Prompt, MaxCheckText),
            first is null ? null : new XElement(n + "formula1", first), second is null ? null : new XElement(n + "formula2", second));

        // A formula left as it was goes on meaning the same cells, also when the check begins at another cell from now on.
        string? Kept(int i) => before?.Kind == d.Kind && (i == 0 ? (before.First, d.First) : (before.Second, d.Second)) is var (was, now) && was == now && IsFormula(was) && old!.Tree(i) is { } tree ? Printer.Print(tree, FormulaSyntax.InFile, at.Row, at.Col) : null;

        (string, string, string?) Limits(string name)
        {
            if (d.Comparison is not { } comparison)
            {
                return (name, d.Kind is CheckKind.Date or CheckKind.Time or CheckKind.Length ? "0" : CellCheck.NoLimit, null);
            }
            var low = Kept(0) ?? CheckLimit(sheet, d, d.First, at);
            var high = comparison is Comparison.Between or Comparison.NotBetween ? Kept(1) ?? CheckLimit(sheet, d, d.Second, at) : null;
            return high is not null && double.TryParse(low, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(high, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && x > y ? (name, high, low) : (name, low, high);
        }
    }

    /// <summary>A limit as typed: a number, a date, a time, a cell or a formula.</summary>
    private string CheckLimit(Sheet sheet, CheckDraft d, string typed, CellPos at)
    {
        if (typed.Trim().Length == 0)
        {
            throw new EditRefusedException("refused.checkLimit");
        }
        var text = Operand(sheet, typed, at, true, "refused.checkFormula");
        // "12" is hardly meant for the twelfth of January 1900, nor "8" for eight days.
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && !typed.TrimStart().StartsWith('=') && (d.Kind == CheckKind.Date && n < 367 || d.Kind == CheckKind.Time && n >= 1))
        {
            throw new EditRefusedException(d.Kind == CheckKind.Date ? "refused.checkDate" : "refused.checkTime");
        }
        return text;
    }

    private static string ListItems(IReadOnlyList<string> items)
    {
        var list = items.Select(i => i.Trim()).Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0)
        {
            throw new EditRefusedException("refused.checkEmpty");
        }
        if (list.Find(i => i.Contains(',')) is { } wrong)
        {
            // The file divides the items with commas, whatever the language.
            throw new EditRefusedException("refused.checkComma", wrong);
        }
        var text = Quoted(string.Join(',', list));
        return text.Length <= MaxCheckText ? text : throw new EditRefusedException("refused.checkLong");
    }

    /// <summary>The cells a list comes from: a range (always the same one, however it was typed), a name or a formula giving one.</summary>
    private string ListSource(Sheet sheet, string typed, CellPos at)
    {
        var tree = ReadFormula(sheet, typed[0] == '=' ? typed : "=" + typed, at, "refused.checkFormula");
        while (tree is ParenNode p)
        {
            tree = p.Arg;
        }
        if (tree is AreaNode a && a.At(at.Row, at.Col) is { } area)
        {
            if (area.Rows > 1 && area.Cols > 1)
            {
                throw new EditRefusedException("refused.checkSource");
            }
            tree = AreaNode.From(a.Sheet is { } s && string.Equals(s.Name, sheet.Name, StringComparison.OrdinalIgnoreCase) ? null : a.Sheet, area, a.Shape, (true, true, true, true), at.Row, at.Col);
        }
        if (tree is NameNode name && Book.FindName(name.Name, sheet) is null || tree is not (AreaNode or NameNode or CallNode))
        {
            throw new EditRefusedException("refused.checkSource");
        }
        return Printer.Print(tree, FormulaSyntax.InFile, at.Row, at.Col);
    }

    // ---- Back to what the user gave ----

    /// <summary>The check as the user could have given it; null when it has something that cannot be given here.</summary>
    public CheckDraft? Draft(Sheet sheet, CellCheck check)
    {
        if (!check.IsKnown)
        {
            return null;
        }
        var draft = new CheckDraft(check.Kind)
        {
            Level = check.Level, IsEnforced = check.IsEnforced, HasArrow = check.HasArrow || check.Kind != CheckKind.List, AllowsBlank = check.AllowsBlank,
            Prompt = check.Prompt, PromptTitle = check.PromptTitle, Problem = check.Problem, ProblemTitle = check.ProblemTitle,
        };
        string Typed(int i) => "=" + Printer.Print(check.Tree(i)!, Syntax, check.Origin.Row, check.Origin.Col);
        switch (check.Kind)
        {
            case CheckKind.Any:
                return draft;
            case CheckKind.List:
                return check.Items is { } items ? draft with { Items = items } : draft with { First = Typed(0) };
            case CheckKind.Formula:
                return draft with { First = Typed(0) };
        }
        return check.HasNoLimit ? draft : draft with { Comparison = check.Comparison, First = CheckValue(check, 0), Second = check.Comparison is Comparison.Between or Comparison.NotBetween ? CheckValue(check, 1) : "" };
    }

    /// <summary>A limit of a check as it can be typed: a plain value, or a formula with the "=" sign.</summary>
    public string CheckValue(CellCheck check, int index)
    {
        var tree = check.Tree(index);
        while (tree is ParenNode p)
        {
            tree = p.Arg;
        }
        double? plain = tree switch { NumberNode n => n.Value, UnaryNode { Op: '-', Arg: NumberNode n } => -n.Value, _ => null };
        return tree is null ? "" : plain is not { } v ? "=" + Printer.Print(tree, Syntax, check.Origin.Row, check.Origin.Col)
            : InputText(v, new CellStyle { Format = check.Kind switch { CheckKind.Date => BuiltInFormats.ShortDate, CheckKind.Time => "h:mm:ss", _ => "General" } });
    }

    /// <summary>A limit of a check for reading, worked out for one of its cells when it is a formula.</summary>
    public string CheckLimitAt(Sheet sheet, CellCheck check, int index, CellPos at)
    {
        if (sheet.Checks.LimitAt(check, index, at.Row, at.Col) is not { } v)
        {
            return CheckValue(check, index);
        }
        var minutes = v * 1440;
        return InputText(v, new CellStyle { Format = check.Kind switch { CheckKind.Date => BuiltInFormats.ShortDate, CheckKind.Time when Math.Abs(minutes - Math.Round(minutes)) < 1e-6 => "h:mm", CheckKind.Time => "h:mm:ss", _ => "General" } });
    }

    // ---- Typing ----

    /// <summary>
    /// Runs an entry and looks at its result before it is finished: when it does not suit the check of a cell, the entry
    /// is taken back. Looking first would not do, because a check may ask about other cells ("not twice in the column").
    /// </summary>
    /// <param name="name">The name of the step.</param>
    /// <param name="sheet">The sheet.</param>
    /// <param name="where">What undoing selects.</param>
    /// <param name="cells">The cells that are looked at.</param>
    /// <param name="accept">Everything will do.</param>
    /// <param name="action">The entry.</param>
    /// <param name="grows">The cells get their checks by the entry itself, as a new row of a table does.</param>
    private void DoChecked(string name, Sheet sheet, Area where, IEnumerable<CellPos> cells, bool accept, Action action, bool grows = false, bool onlyStops = false)
    {
        List<(CellPos At, CellCheck? Check)> Asked() => accept || sheet.Checks.IsEmpty ? [] : [.. cells.Select(p => (At: p, Check: sheet.Checks.At(p.Row, p.Col))).Where(x => x.Check is { IsEnforced: true, Kind: not CheckKind.Any, IsKnown: true } && (!onlyStops || x.Check.Level == CheckLevel.Stop))];
        var look = Asked();
        Do(name, sheet, where, () =>
        {
            action();
            if (grows)
            {
                look = Asked();
            }
            if (look.Count == 0)
            {
                return;
            }
            Book.Settle();
            CheckFailedException? wrong = null;
            foreach (var (at, check) in look)
            {
                // The strictest one counts.
                if ((wrong is null || check!.Level < wrong.Check.Level) && !sheet.Checks.Suits(check!, at.Row, at.Col))
                {
                    wrong = new CheckFailedException(sheet, check!, at);
                    if (check!.Level == CheckLevel.Stop)
                    {
                        break;
                    }
                }
            }
            if (wrong is not null)
            {
                throw wrong;
            }
        });
    }

    /// <summary>Something typed that is in the list of its cell gets the list's own spelling.</summary>
    private static Cell AsInList(Sheet sheet, int row, int col, Cell cell) => cell.Formula is null && cell.Constant.IsText && sheet.Checks.At(row, col) is { } check && !sheet.Checks.IsThere(check, row, col, cell.Constant, StringComparison.Ordinal) && sheet.Checks.ChoicesAt(row, col)?.Find(cell.Constant) is { Value: { IsText: true } value } && value.Text != cell.Constant.Text ? new Cell(value, null, cell.Style, cell.Extra) : cell;

    /// <summary>Puts one of the choices of a cell into it.</summary>
    public void Choose(Sheet sheet, int row, int col, Choice choice)
    {
        if (sheet.MergeAt(row, col) is { } m)
        {
            (row, col) = (m.Row1, m.Col1);
        }
        using var note = Note(sheet, Area.Of(row, col), () => new ChooseStep(choice.Text));
        CheckCells(sheet, Area.Of(row, col));
        if (sheet.Cells.Get(row, col) is { Formula: null } old && old.Constant.Equals(choice.Value))
        {
            note?.Keep();
            return;
        }
        var style = sheet.StyleAt(row, col);
        var look = Book.Styles[style];
        Do("undo.choose", sheet, Area.Of(row, col), () =>
        {
            var change = new StyleChange();
            if (choice.Format is { } format && NumberFormat.For(look.Format).IsGeneral)
            {
                // As when a date is typed: the cell takes on the look of what gets into it.
                change = change with { Format = format };
            }
            // A text that looks like a number has to stay a text.
            var quote = choice.Value.IsText && !NumberFormat.For(look.Format).IsText && NeedsQuote(choice.Value.Text);
            if (quote != look.QuotePrefix)
            {
                change = change with { QuotePrefix = quote };
            }
            var cell = new Cell(choice.Value, null, change == new StyleChange() ? style : Book.Styles.With(style, change));
            Book.Put(sheet, row, col, cell);
            Refit(sheet, row, cell);
        });
    }

    // ---- Checks go with their cells ----

    /// <summary>
    /// Copied cells bring their checks along. When none of them has one, the checks at the target stay: a plain copy must
    /// not take away the list of a cell unnoticed.
    /// </summary>
    private void PasteChecks(Clip clip, Sheet sheet, Area target, Func<Area, IEnumerable<Area>> map, bool transpose)
    {
        if (CheckEdit.Concerns(clip.Xml, clip.Area))
        {
            var edit = new CheckEdit(Book, sheet);
            edit.Take(clip.Sheet, clip.Xml, clip.Area, target, map, transpose ? (tree, _, _) => TurnOver(tree) : null);
            edit.Save();
        }
    }

    private void FillChecks(Sheet sheet, Area source, Area area)
    {
        if (CheckEdit.Concerns(sheet.Xml, source))
        {
            var edit = new CheckEdit(Book, sheet);
            edit.Take(sheet, sheet.Xml, source, area, a => RuleEdit.Repeat(a.Move(-source.Row1, -source.Col1), source.Rows, source.Cols, source.TopLeft, area));
            edit.Save();
        }
    }

    /// <summary>Checks go along with cut cells; see <see cref="MoveRules"/>, which has seen to the fixed references.</summary>
    private void MoveChecks(Sheet from, Area source, Sheet sheet, Area target, Func<Node, CellPos, CellPos, Node> follow)
    {
        var before = from.Xml;
        if (!CheckEdit.Concerns(before, source))
        {
            return;
        }
        ClearChecks(from, source);
        var edit = new CheckEdit(Book, sheet);
        edit.Take(from, before, source, target, a => [a.Move(target.Row1 - source.Row1, target.Col1 - source.Col1)], follow);
        edit.Save();
    }

    private void ClearChecks(Sheet sheet, Area area)
    {
        if (CheckEdit.Concerns(sheet.Xml, area))
        {
            var edit = new CheckEdit(Book, sheet);
            edit.Clear(area);
            edit.Save();
        }
    }
}
