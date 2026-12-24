// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Values put into cells by a macro, not typed by the user.</summary>
public sealed partial class Editor
{
    /// <summary>
    /// Puts values into cells as they are: nothing in them is read as a formula, a date or a number. A check that lets nothing
    /// else in counts for them as well.
    /// </summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="area">The cells.</param>
    /// <param name="value">What gets into each, counted from the first one.</param>
    /// <param name="format">How numbers are shown in cells that have no format yet.</param>
    /// <param name="accept">The checks of the cells do not count: they are not for the macros of Excel, either.</param>
    internal void SetValues(Sheet sheet, Area area, Func<int, int, CellValue> value, Func<int, int, string?>? format, bool accept = false)
    {
        if (sheet.MergeAt(area.Row1, area.Col1) is { } merged && (area.IsSingle || merged == area))
        {
            area = Area.Of(merged.Row1, merged.Col1);
        }
        CheckCells(sheet, area);
        if (area.Count > 2_000_000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        // Below or beside a table one value makes it longer, as when it is typed.
        var grows = area.IsSingle && value(0, 0) is { IsEmpty: false } one ? GrowthFor(sheet, area.Row1, area.Col1, one.IsText ? one.Text : "1") : null;
        var covered = sheet.Merges.Any(m => m.Overlaps(area));
        var looked = sheet.Checks.IsEmpty ? [] : from c in sheet.Checks.All from x in c.Areas let part = x.Intersect(area) where part is not null from i in Enumerable.Range(0, (int)Math.Min(part.Value.Count, 1000)) select new CellPos(part.Value.Row1 + i / part.Value.Cols, part.Value.Col1 + i % part.Value.Cols);
        DoChecked("undo.macro", sheet, area, looked, accept, () =>
        {
            if (grows is var (table, down))
            {
                if (down)
                {
                    AddRows(table, 1);
                }
                else
                {
                    AddColumns(table, 1);
                }
            }
            else if (!area.IsSingle)
            {
                GrowFor(sheet, area);
            }
            for (var r = area.Row1; r <= area.Row2; r++)
            {
                for (var c = area.Col1; c <= area.Col2; c++)
                {
                    if (!covered || sheet.MergeAt(r, c) is not { } m || m.TopLeft == new CellPos(r, c))
                    {
                        PutValue(sheet, r, c, value(r - area.Row1, c - area.Col1), format is null ? null : (r - area.Row1, c - area.Col1, format));
                    }
                }
            }
        }, grows is not null || !area.IsSingle, onlyStops: true);
    }

    private void PutValue(Sheet sheet, int row, int col, CellValue value, (int Row, int Col, Func<int, int, string?> Of)? format)
    {
        var style = sheet.StyleAt(row, col);
        var look = Book.Styles[style];
        if (value.IsText)
        {
            if (value.Text.Length > FunctionTable.MaxText)
            {
                throw new FormulaLimitException();
            }
            if (value.Text.Contains('\n') && !look.Wrap)
            {
                style = Book.Styles.With(style, new StyleChange { Wrap = true });
            }
        }
        else if (value.IsNumber)
        {
            if (!double.IsFinite(value.Number))
            {
                value = ErrorCode.Num;
            }
            else if (NumberFormat.For(look.Format) is { IsText: true })
            {
                // What gets into a cell for texts is one.
                value = NumberFormat.General(value.Number, Book.Culture);
            }
            else if (format is var (r, c, of) && NumberFormat.For(look.Format).IsGeneral && of(r, c) is { } code)
            {
                style = Book.Styles.With(style, new StyleChange { Format = code });
            }
        }
        if (look.QuotePrefix && !value.IsText)
        {
            style = Book.Styles.With(style, new StyleChange { QuotePrefix = false });
        }
        if (value is { IsText: true, Text: { Length: > 1 } text } && text[0] is '=' or '+' or '-' or '@' && !NumberFormat.For(look.Format).IsText)
        {
            // It is a text and stays one, also when somebody looks at it (F2) and leaves it as it is.
            style = Book.Styles.With(style, new StyleChange { QuotePrefix = true });
        }
        var cell = new Cell(value, null, style);
        Book.Put(sheet, row, col, cell);
        Refit(sheet, row, cell);
    }

    /// <summary>The format of a cell, when it says something about numbers.</summary>
    internal string? FormatAt(Sheet sheet, int row, int col)
    {
        var code = Book.Styles[sheet.StyleAt(row, col)].Format;
        return NumberFormat.For(code) is { IsGeneral: false, IsText: false } ? code : null;
    }

    /// <summary>The format for what a formula of a macro gives; its references count from A1.</summary>
    internal string? FormatFor(Node node, Sheet sheet, Func<string, string?> named) => FormatOf(node, sheet, 0, 0, named);
}
