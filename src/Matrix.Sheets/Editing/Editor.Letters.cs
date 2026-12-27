// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Letters inside one cell with looks of their own, check boxes in cells.</summary>
public sealed partial class Editor
{
    /// <summary>Why the letters of a cell cannot look different from each other; null when they can.</summary>
    public string? LettersProblem(Sheet sheet, int row, int col)
    {
        if (!sheet.IsWorksheet)
        {
            return "refused.notWorksheet";
        }
        var at = Owner(sheet, new CellPos(row, col));
        return sheet.Cells.Get(at.Row, at.Col) is { Formula: null, Constant: { IsText: true, Text.Length: > 0 } } ? null : "refused.letters";
    }

    /// <summary>The text of a cell with the looks of its letters; null when it has none.</summary>
    public RichText? LettersOf(Sheet sheet, int row, int col) => Owner(sheet, new CellPos(row, col)) is var at ? RichText.Of(Book.Styles, sheet.Cells.Get(at.Row, at.Col)) : null;

    /// <summary>Changes the looks of some letters of a text.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="row">The row.</param>
    /// <param name="col">The column.</param>
    /// <param name="start">The first letter.</param>
    /// <param name="length">How many.</param>
    /// <param name="change">What changes on them; only what is about letters counts.</param>
    public void SetLetters(Sheet sheet, int row, int col, int start, int length, StyleChange change)
    {
        (row, col) = Owner(sheet, new CellPos(row, col));
        change = change.Letters;
        using var note = Note(sheet, Area.Of(row, col), () => new LettersStep(start, length, change));
        CheckCells(sheet, Area.Of(row, col), false);
        CheckPivots(sheet, Area.Of(row, col));
        if (LettersProblem(sheet, row, col) is { } problem)
        {
            throw new EditRefusedException(problem);
        }
        var cell = sheet.Cells.Get(row, col)!;
        var old = RichText.Of(Book.Styles, cell)!;
        if (length <= 0 || start >= old.Text.Length || !change.IsOfLetters)
        {
            note?.Keep();
            return;
        }
        Do("undo.letters", sheet, Area.Of(row, col), () =>
        {
            Book.Put(sheet, row, col, old.With(start, length, change).ToCell(cell.Style, cell.Extra));
            Remeasure(sheet, row);
        });
    }

    /// <summary>A row whose height follows its content is measured again.</summary>
    private void Remeasure(Sheet sheet, int row)
    {
        if (sheet.Cells.Props(row) is { Height: not null, CustomHeight: false } p)
        {
            Book.PutRow(sheet, row, p with { Height = null });
        }
    }

    /// <summary>A cell with another format, from one with letters of different looks: what the change says about letters holds for all of them.</summary>
    private Cell Restyled(Cell cell, int style, StyleChange change) =>
        cell.Extra?.Rich is not null && change.IsOfLetters && RichText.Of(Book.Styles, cell) is { } rich ? rich.With(0, rich.Text.Length, change).ToCell(style, cell.Extra) : cell.WithStyle(style);

    /// <summary>A cell with a wholly other format: with another font all its letters look the same again.</summary>
    private Cell Restyled(Cell cell, int style) => cell.Extra?.Rich is not null && !Book.Styles.HasSameFont(cell.Style, style) ? new Cell(cell.Constant, null, style) : cell.WithStyle(style);

    /// <summary>What was typed into a text keeps the looks of the letters that are still there.</summary>
    private Cell WithLettersOf(Cell? old, Cell now) =>
        old?.Extra?.Rich is not null && now.Formula is null && now.Constant is { IsText: true, Text.Length: > 0 } && old.Constant.IsText && RichText.Of(Book.Styles, old) is { } rich ? rich.Typed(now.Constant.Text).ToCell(now.Style) : now;

    // ---- Check boxes ----

    /// <summary>The cell shows a box that is ticked or not.</summary>
    public bool IsBox(Sheet sheet, int row, int col) => sheet.IsWorksheet && sheet.BoxAt(row, col) is not null;

    /// <summary>
    /// Puts check boxes into cells, or takes them away. A box is a way to show TRUE and FALSE: empty cells get FALSE, what stands in the others stays, and shows as a box
    /// only when it is one of the two. Taken away, both go.
    /// </summary>
    public void SetBoxes(Sheet sheet, IReadOnlyList<Area> areas, bool on)
    {
        using var note = Note(sheet, areas, () => new BoxStep(on));
        foreach (var a in areas)
        {
            CheckCells(sheet, a);
            CheckCells(sheet, a, false);
        }
        // Of whole columns as many cells as the list has rows: a million boxes are not what is meant.
        var used = sheet.UsedArea;
        var first = used.Rows > 1 && LooksLikeHeader(sheet, used) ? 1 : 0;
        var shown = WithoutFiltered(sheet, [.. areas.Select(a => a.IsWholeCols ? a with { Row1 = first, Row2 = used.Row2, Col2 = Math.Min(a.Col2, Math.Max(a.Col1, used.Col2)) } : a.IsWholeRows ? a with { Col2 = used.Col2 } : a)]);
        if (shown.Sum(a => a.Count) > 1_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        note?.Keep();
        Do(on ? "undo.boxes" : "undo.noBoxes", sheet, areas[0], () =>
        {
            foreach (var a in shown)
            {
                for (var r = a.Row1; r <= a.Row2; r++)
                {
                    Formulas.WorkGuard.Tick(a.Cols);
                    for (var c = a.Col1; c <= a.Col2; c++)
                    {
                        if (sheet.MergeAt(r, c) is { } m && m.TopLeft != new CellPos(r, c))
                        {
                            continue;
                        }
                        var cell = sheet.Cells.Get(r, c);
                        var style = sheet.StyleAt(r, c);
                        if (!on && !Book.Styles[style].IsBox)
                        {
                            continue;
                        }
                        var look = Book.Styles.With(style, new StyleChange { IsBox = on });
                        var blank = cell is null || cell.IsBlank;
                        Book.Put(sheet, r, c, on ? blank ? sheet.IsFreeAt(r, c) ? new Cell(false, null, look) : new Cell(CellValue.Empty, null, look) : cell!.WithStyle(look)
                            : cell is { Formula: null, Constant.IsBool: true } or null ? new Cell(CellValue.Empty, null, look) : cell.WithStyle(look));
                    }
                }
                KeepColumnFormulas(sheet, a);
            }
        });
    }

    /// <summary>Ticks the boxes in some cells, or takes the ticks away. What a formula says stays.</summary>
    public void Tick(Sheet sheet, IReadOnlyList<Area> areas, bool on)
    {
        using var note = Note(sheet, areas, () => new TickStep(on));
        var boxes = Boxes(sheet, areas).Where(b => b.Cell is not { Formula: not null }).ToList();
        foreach (var (row, col, _) in boxes)
        {
            CheckCells(sheet, Area.Of(row, col));
        }
        note?.Keep();
        if (boxes.Count == 0)
        {
            return;
        }
        DoChecked("undo.tick", sheet, boxes.Count == 1 ? Area.Of(boxes[0].Row, boxes[0].Col) : areas[0], boxes.Take(1000).Select(b => new CellPos(b.Row, b.Col)), false, () =>
        {
            foreach (var (row, col, _) in boxes)
            {
                Book.Put(sheet, row, col, new Cell(on, null, sheet.StyleAt(row, col)));
            }
        });
    }

    /// <summary>The cells of an area that show a box, and can be seen.</summary>
    public IEnumerable<(int Row, int Col, Cell? Cell)> Boxes(Sheet sheet, IReadOnlyList<Area> areas)
    {
        foreach (var a in WithoutFiltered(sheet, areas))
        {
            if (a.IsWholeCols || a.IsWholeRows || a.Count > 100_000)
            {
                foreach (var (r, c, cell) in sheet.Cells.In(a))
                {
                    if (sheet.BoxAt(r, c) is not null)
                    {
                        yield return (r, c, cell);
                    }
                }
                continue;
            }
            for (var r = a.Row1; r <= a.Row2; r++)
            {
                for (var c = a.Col1; c <= a.Col2; c++)
                {
                    if (sheet.BoxAt(r, c) is not null)
                    {
                        yield return (r, c, sheet.Cells.Get(r, c));
                    }
                }
            }
        }
    }

    // ---- Named styles ----

    /// <summary>The named styles there are to choose from: those of the file, and Excel's own ones.</summary>
    public IReadOnlyList<NamedStyle> CellStyles => Book.Styles.Named(Hungarian, Accounting);

    /// <summary>The style a cell has; null when it is the ordinary one.</summary>
    public NamedStyle? CellStyleAt(Sheet sheet, int row, int col) => Book.Styles.NameOf(sheet.StyleAt(row, col), Hungarian, Accounting) is { BuiltIn: not 0 } style ? style : null;

    /// <summary>What the style of a format is called.</summary>
    internal string StyleNameOf(int style) => Book.Styles.NameOf(style, Hungarian, Accounting)?.Name ?? (Hungarian ? BuiltInCellStyles.Normal.Hungarian : BuiltInCellStyles.Normal.English);

    private string Accounting(int decimals)
    {
        var (symbol, _) = Formats.FormatEdit.Currency(Book.Culture);
        return Formats.FormatEdit.Build(new Formats.FormatChoice(Formats.FormatKind.Accounting) { Symbol = symbol, Decimals = decimals });
    }

    internal NamedStyle StyleNamed(string name, int? builtIn) =>
        (builtIn is { } id ? CellStyles.FirstOrDefault(s => s.BuiltIn == id) : null) ?? CellStyles.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) ?? throw new EditRefusedException("refused.noStyle", name);

    /// <summary>Gives cells the look of a named style. What the style does not speak of stays: that of a price leaves the colours, that of a title the numbers.</summary>
    public void ApplyStyle(Sheet sheet, IReadOnlyList<Area> areas, NamedStyle style)
    {
        using var note = Note(sheet, areas, () => new NamedStyleStep(style.IsOwn ? style.Name : "", style.BuiltIn));
        foreach (var a in areas)
        {
            CheckCells(sheet, a, false);
        }
        if (areas.Where(a => a is { IsWholeCols: false, IsWholeRows: false }).Sum(a => a.Count) > 3_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        Do("undo.cellStyle", sheet, areas[0], () =>
        {
            var locks = LocksOf(sheet, areas);
            var known = Listed(style);
            foreach (var a in areas.Any(a => a.IsWholeCols) ? areas : WithoutFiltered(sheet, areas))
            {
                EachStyle(sheet, a, (_, _, id) => Book.Styles.WithNamed(id, known), Restyled);
                if (a.IsWholeCols)
                {
                    Book.PutColumns(sheet, a.Col1, a.Col2, c => c with { Style = Book.Styles.WithNamed(c.Style ?? 0, known) });
                }
                else if (a.IsWholeRows)
                {
                    for (var r = a.Row1; r <= a.Row2; r++)
                    {
                        var p = sheet.Cells.Props(r);
                        Book.PutRow(sheet, r, p with { Style = Book.Styles.WithNamed(p.Style ?? 0, known) });
                    }
                }
                foreach (var row in sheet.Cells.Rows(a.Row1, a.Row2).Select(r => r.Row).ToList())
                {
                    Remeasure(sheet, row);
                }
            }
            locks?.Invoke();
        });
    }

    /// <summary>The style as the file has it; one of Excel's that has not been used yet is put into its list.</summary>
    private NamedStyle Listed(NamedStyle style)
    {
        if (style.Xf >= 0)
        {
            return style;
        }
        var (list, made) = Book.Styles.Listing(style);
        Book.SetCellStyles(list);
        return made;
    }

    /// <summary>Makes a style of the user's own out of the look of a cell; an own one of that name changes, and with it all cells that have it.</summary>
    public void KeepStyle(string name, Sheet sheet, int row, int col, bool replace = false)
    {
        name = name.Trim();
        using var note = Note(sheet, Area.Of(row, col), () => new NewStyleStep(name) { Replace = replace ? true : null });
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        if (name.Length is 0 or > 255 || name.Any(char.IsControl))
        {
            throw new EditRefusedException("refused.styleName");
        }
        var old = CellStyles.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (old is not null && (!replace || !old.IsOwn))
        {
            throw new EditRefusedException("refused.styleTaken", old.Name);
        }
        if (old is null && Book.Styles.HasName(name))
        {
            // "Total" is shown as "Összesen" here, but that is what the file calls it.
            throw new EditRefusedException("refused.styleTaken", name);
        }
        var id = sheet.StyleAt(row, col);
        Do(old is null ? "undo.newStyle" : "undo.changeStyle", sheet, Area.Of(row, col), () =>
        {
            var (list, made) = Book.Styles.Listing(old?.Name ?? name, id, old);
            Book.SetCellStyles(list);
            if (old is not null)
            {
                EveryStyle(x => Book.Styles.Follow(x, old.Xf, made));
            }
            else
            {
                var now = Book.Styles.WithNamed(id, made);
                Book.Put(sheet, row, col, sheet.Cells.Get(row, col)?.WithStyle(now) ?? new Cell(CellValue.Empty, null, now));
            }
        });
    }

    /// <summary>Takes one of the user's own styles out of the list. The cells that have it keep their look.</summary>
    public void DeleteStyle(string name, Sheet sheet)
    {
        using var note = Note(sheet, [], () => new DeleteStyleStep(name));
        var old = StyleNamed(name, null);
        if (!old.IsOwn)
        {
            throw new EditRefusedException("refused.styleFixed", old.Name);
        }
        Do("undo.deleteStyle", sheet, Area.Of(0, 0), () =>
        {
            var isShared = Book.Styles.IsShared(old);
            Book.SetCellStyles(Book.Styles.Without(old));
            if (!isShared)
            {
                EveryStyle(x => Book.Styles.Leave(x, old.Xf));
            }
        });
    }

    /// <summary>Changes the formats of all cells, rows and columns of the workbook, those of protected sheets as well: the look of a style is not a thing of a sheet.</summary>
    private void EveryStyle(Func<int, int> change)
    {
        foreach (var s in Book.Sheets.Where(s => s.IsWorksheet))
        {
            foreach (var (r, c, cell) in s.Cells.In(Area.Whole).ToList())
            {
                if (change(cell.Style) is var now && now != cell.Style)
                {
                    Book.Put(s, r, c, Restyled(cell, now));
                }
            }
            foreach (var (row, data) in s.Cells.Rows().Where(r => r.Data.Props.Style is not null).ToList())
            {
                if (change(data.Props.Style!.Value) is var now && now != data.Props.Style)
                {
                    Book.PutRow(s, row, data.Props with { Style = now });
                }
            }
            foreach (var span in s.Columns.Where(c => c.Style is not null).ToList())
            {
                if (change(span.Style!.Value) is var now && now != span.Style)
                {
                    Book.PutColumns(s, span.First, span.Last, c => c with { Style = now });
                }
            }
        }
    }
}
