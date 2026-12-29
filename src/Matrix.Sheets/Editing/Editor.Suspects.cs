// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What can be done about cells that look like a slip. Nothing of it happens by itself.</summary>
public sealed partial class Editor
{
    /// <summary>
    /// The user has said that these cells are all right as they are (or wants to hear of them again). It stands in the file the way Excel writes it, so Excel is quiet about them as well.
    /// </summary>
    public void SetQuiet(Sheet sheet, IReadOnlyList<Area> areas, SuspectKind kind, bool isQuiet)
    {
        using var note = Note(sheet, areas, () => new QuietStep(kind, isQuiet));
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        CheckOpen(sheet);
        if (kind.IsOld())
        {
            // Old numbers are never all right.
            return;
        }
        note?.Keep();
        var xml = isQuiet ? Quietened(sheet, areas, kind) : Heard(sheet, areas, kind);
        if (!XNode.DeepEquals(xml, sheet.Element("ignoredErrors")))
        {
            Do(isQuiet ? "undo.quiet" : "undo.loud", sheet, areas[0], () => Book.SetXml(sheet, "ignoredErrors", xml));
        }
    }

    /// <summary>
    /// A formula with results of Excel that this program would not give is worked out here all the same, because the user has asked for it: from now on it is one like those typed here.
    /// </summary>
    public void WorkOutHere(Sheet sheet, CellPos at)
    {
        if (sheet.Cells.Get(at.Row, at.Col) is not { Formula: { Tree: { } tree } f } cell)
        {
            return;
        }
        CheckCells(sheet, Area.Of(at.Row, at.Col));
        Do("undo.type", sheet, Area.Of(at.Row, at.Col), () => Book.Put(sheet, at.Row, at.Col, new Cell(CellValue.Empty, new Formula(tree, null, f.Kind, f.Kind == FormulaKind.Array ? f.ArrayArea : null), cell.Style)));
    }

    private static XElement Quietened(Sheet sheet, IReadOnlyList<Area> areas, SuspectKind kind)
    {
        var all = sheet.Element("ignoredErrors") is { } old ? new XElement(old) : new XElement(Sheet.Ns + "ignoredErrors");
        string[] names = kind switch
        {
            SuspectKind.Error => ["evalError"],
            SuspectKind.TextNumber => ["numberStoredAsText"],
            SuspectKind.TextDate => ["numberStoredAsText", "twoDigitTextYear"],
            SuspectKind.Omits => ["formulaRange"],
            // Excel has one word for cells of tables and another one for all others.
            _ => ["formula", "calculatedColumn"],
        };
        var mine = all.Elements().FirstOrDefault(e => e.Attributes().Where(a => a.Name != "sqref").Select(a => a.Name.LocalName).Order().SequenceEqual(names.Order()) && names.All(n => Sheet.Flag(e, n, false)));
        var cells = RuleEdit.Join([.. mine is null ? [] : RuleEdit.Without(A1.Ranges((string?)mine.Attribute("sqref")), areas), .. areas]);
        if (mine is null)
        {
            all.Add(mine = new XElement(Sheet.Ns + "ignoredError"));
            foreach (var n in names)
            {
                mine.SetAttributeValue(n, 1);
            }
        }
        mine.SetAttributeValue("sqref", string.Join(' ', cells.Select(a => A1.Range(a))));
        // Excel writes the cells first.
        mine.ReplaceAttributes(mine.Attributes().OrderBy(a => a.Name != "sqref").ToList());
        return all;
    }

    /// <summary>The list without these cells; null when nothing is left of it.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="areas">The cells.</param>
    /// <param name="kind">Only what is quiet about this; null: about anything.</param>
    private static XElement? Heard(Sheet sheet, IReadOnlyList<Area> areas, SuspectKind? kind)
    {
        if (sheet.Element("ignoredErrors") is not { } old)
        {
            return null;
        }
        var all = new XElement(old);
        foreach (var e in all.Elements().Where(e => e.Name.LocalName == "ignoredError").ToList())
        {
            var own = A1.Ranges((string?)e.Attribute("sqref"));
            if (kind is { } k && !SheetSuspects.Attributes.Any(a => a.Kinds.Contains(k) && Sheet.Flag(e, a.Name, false)))
            {
                continue;
            }
            var left = RuleEdit.Without(own, areas);
            if (left.Sum(a => a.Count) == own.Sum(a => a.Count))
            {
                continue;
            }
            if (left.Count == 0)
            {
                e.Remove();
            }
            else
            {
                e.SetAttributeValue("sqref", string.Join(' ', left.Select(a => A1.Range(a))));
            }
        }
        return all.HasElements ? all : null;
    }

    /// <summary>Something else stands in these cells now: that they were all right before says nothing about them. (Excel forgets it, too.)</summary>
    private void HearAgain(Sheet sheet, IReadOnlyList<Area> areas)
    {
        if (sheet.Element("ignoredErrors") is { } old && Heard(sheet, areas, null) is var xml && !XNode.DeepEquals(xml, old))
        {
            Book.SetXml(sheet, "ignoredErrors", xml);
        }
    }

    /// <summary>Texts that are numbers, amounts or days become what they look like. Codes such as 0012 stay what they are, and so does every other text.</summary>
    public void MakeNumbers(Sheet sheet, IReadOnlyList<Area> areas)
    {
        using var note = Note(sheet, areas, () => new MakeNumbersStep());
        foreach (var a in areas)
        {
            CheckCells(sheet, a);
        }
        var cells = WithoutFiltered(sheet, areas).SelectMany(a => sheet.Cells.In(a)).Where(c => c.Cell is { Formula: null, Constant.IsText: true }).Select(c => (c.Row, c.Col, c.Cell, Meant: SheetSuspects.Meant(c.Cell.Constant.Text, Book))).Where(c => c.Meant is not null).ToList();
        note?.Keep();
        if (cells.Count == 0)
        {
            return;
        }
        Do("undo.numbers", sheet, areas[0], () =>
        {
            foreach (var (row, col, cell, meant) in cells)
            {
                WorkGuard.Tick();
                Book.Put(sheet, row, col, new Cell(meant!.Value.Value, null, NumberStyle(sheet, row, col, cell.Style, meant.Value.Format)));
            }
            HearAgain(sheet, Below(cells.Select(c => new CellPos(c.Row, c.Col))));
        });
    }

    /// <summary>What a cell whose text is a number would show if it were one; null when it is none.</summary>
    public string? NumberFor(Sheet sheet, CellPos at) => sheet.Cells.Get(at.Row, at.Col) is { Formula: null, Constant.IsText: true } cell && SheetSuspects.Meant(cell.Constant.Text, Book) is { } meant
        ? NumberFormat.For(meant.Format ?? "General").Format(meant.Value, Book.Culture, Book.Date1904).Text.Trim() : null;

    /// <summary>Cells as areas, those below each other in one piece.</summary>
    private static List<Area> Below(IEnumerable<CellPos> cells)
    {
        var all = new List<Area>();
        foreach (var c in cells.OrderBy(c => c.Col).ThenBy(c => c.Row))
        {
            if (all.Count > 0 && all[^1] is var last && last.Col1 == c.Col && last.Row2 + 1 == c.Row)
            {
                all[^1] = last with { Row2 = c.Row };
            }
            else
            {
                all.Add(Area.Of(c.Row, c.Col));
            }
        }
        return all;
    }

    /// <summary>The look of a cell whose text becomes a number: one that is only for texts would make a text of it again as soon as somebody types into it.</summary>
    private int NumberStyle(Sheet sheet, int row, int col, int style, string? typed)
    {
        var look = Book.Styles[style];
        var format = NumberFormat.For(look.Format);
        if (look.QuotePrefix)
        {
            style = Book.Styles.With(style, new StyleChange { QuotePrefix = false });
        }
        if (!format.IsText && !format.IsGeneral)
        {
            return style;
        }
        // As its neighbours have it, if they are of the same kind.
        var wanted = typed is null ? null : NumberFormat.For(typed);
        foreach (var r in (int[])[row - 1, row + 1])
        {
            if (r >= 0 && r < A1.MaxRows && sheet.Cells.Get(r, col) is { Formula: null, Constant.IsNumber: true } beside && NumberFormat.For(Book.Styles[beside.Style].Format) is { IsText: false, IsGeneral: false } its && its.IsDate == (wanted?.IsDate ?? false) && its.IsPercent == (wanted?.IsPercent ?? false))
            {
                return Book.Styles.With(style, new StyleChange { Format = its.Code });
            }
        }
        return Book.Styles.With(style, new StyleChange { Format = typed ?? "General" });
    }

    // ---- What could stand there instead ----

    /// <summary>What a cell would hold if it were like the others: the formula as it is typed, and what that gives; null when nothing can be proposed.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="suspect">What was found.</param>
    public (string Formula, CellValue Result)? ProposalFor(Sheet sheet, Suspect suspect)
    {
        var (row, col) = (suspect.At.Row, suspect.At.Col);
        Node? tree = null;
        if (suspect is { Kind: SuspectKind.Differs or SuspectKind.TypedOver, Like: { } like })
        {
            tree = sheet.Cells.Get(like.Row, like.Col)?.Formula?.Tree;
        }
        else if (suspect is { Kind: SuspectKind.Omits, Range: { } range, Left: { } left } && sheet.Cells.Get(row, col)?.Formula?.Tree is { } own)
        {
            var all = range.Union(left);
            tree = Rewriter.Rewrite(own, n => n is AreaNode { Sheet: null } a && a.At(row, col) == range ? AreaNode.From(null, all, a.Shape, (a.Row1.Abs, a.Col1.Abs, a.Row2.Abs, a.Col2.Abs), row, col) : n);
        }
        if (tree is null || IsFormulaHidden(sheet, row, col))
        {
            return null;
        }
        CellValue result;
        try
        {
            var e = new Eval(Book, sheet, row, col);
            result = e.One(e.Run(tree, false));
        }
        catch (Exception x) when (x is InsufficientExecutionStackException or FormulaLimitException)
        {
            return null;
        }
        return ("=" + Printer.Print(tree, Syntax, row, col), result.IsEmpty ? 0.0 : result);
    }
}
