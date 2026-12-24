// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Templates;

/// <summary>A column of the table of a template.</summary>
internal sealed record TemplateColumn(string Name, double Width)
{
    public string? Format { get; init; }

    /// <summary>As in a file, except that the cell of the same row is written "[@Amount]".</summary>
    public string? Formula { get; init; }

    /// <summary>What can be chosen in its cells.</summary>
    public CheckDraft? Check { get; init; }

    public HAlign? Align { get; init; }
}

/// <summary>Builds a workbook with the same commands the user has, in the language of the program.</summary>
internal sealed partial class TemplateMaker
{
    public TemplateMaker(CultureInfo culture, DateTime today, string firstSheet)
    {
        Today = today.Date;
        IsHungarian = culture.TwoLetterISOLanguageName == "hu";
        Book = Workbook.Create(culture, firstSheet);
        Book.Now = () => Today;
        Editor = new Editor(Book);
    }

    public Workbook Book { get; }

    public Editor Editor { get; }

    public DateTime Today { get; }

    public bool IsHungarian { get; }

    public string Money => IsHungarian ? FormatEdit.Build(new FormatChoice(FormatKind.Currency) { Symbol = "Ft", Decimals = 0 }) : "#,##0.00";

    public string T(string hu, string en) => IsHungarian ? hu : en;

    [GeneratedRegex(@"\[@([^\]]+)\]")]
    private static partial Regex ThisRow();

    private static (int Row, int Col) At(string cell) => A1.TryCell(cell, out var r, out var c) ? (r, c) : throw new ArgumentException(cell);

    /// <summary>A formula as it stands in a file, the way the user would type it.</summary>
    public string Typed(string formula, int row, int col) => "=" + Printer.Print(Parser.Parse(formula, FormulaSyntax.InFile, row, col), Editor.Syntax, row, col);

    public void Put(Sheet sheet, string cell, object value, StyleChange? look = null)
    {
        var (row, col) = At(cell);
        Book.History.Run("template", () => Book.Put(sheet, row, col, value switch
        {
            string s => new Cell(s),
            DateTime d => new Cell(Serial.From(d)),
            _ => new Cell(Convert.ToDouble(value, CultureInfo.InvariantCulture)),
        }));
        Style(sheet, cell, look);
    }

    public void Formula(Sheet sheet, string cell, string formula, StyleChange? look = null)
    {
        var (row, col) = At(cell);
        Editor.SetInput(sheet, row, col, Typed(formula, row, col));
        Style(sheet, cell, look);
    }

    public void Style(Sheet sheet, string cells, StyleChange? look)
    {
        if (look is not null)
        {
            Editor.SetStyle(sheet, [A1.TryRange(cells, out var area) ? area : throw new ArgumentException(cells)], look);
        }
    }

    /// <summary>The name of the page in large letters, and under it what to do.</summary>
    public void Title(Sheet sheet, string title, string hint)
    {
        Put(sheet, "A1", title, new StyleChange { FontSize = 20, Bold = true, Color = 0x1F3864, VAlign = VAlign.Center });
        Put(sheet, "A2", hint, new StyleChange { Italic = true, Color = 0x595959 });
        Editor.SetHeight(sheet, 0, 0, 32);
        Editor.SetHeight(sheet, 1, 1, 20);
    }

    /// <summary>A result the user looks at first, with its name.</summary>
    public void Result(Sheet sheet, int row, string name, string formula, string format)
    {
        Put(sheet, "A" + row, name, new StyleChange { Bold = true, VAlign = VAlign.Center });
        Formula(sheet, "B" + row, formula, new StyleChange { Bold = true, FontSize = 14, Format = format, HAlign = HAlign.Right, Fill = 0xDDEBF7 });
        Editor.SetHeight(sheet, row - 1, row - 1, 22);
    }

    /// <summary>A table with its columns; the rows given are written into it, the others are for the user.</summary>
    public TableInfo Table(Sheet sheet, string topLeft, string name, int rows, IReadOnlyList<TemplateColumn> columns, IReadOnlyList<object[]>? data = null, bool widths = true)
    {
        var (row, col) = At(topLeft);
        for (var i = 0; i < columns.Count; i++)
        {
            // On the left, for the button of the filter covers what is on the right.
            Put(sheet, A1.Cell(row, col + i), columns[i].Name, new StyleChange { Wrap = true, VAlign = VAlign.Center, HAlign = HAlign.Left });
            for (var r = 0; r < (data?.Count ?? 0); r++)
            {
                if (i < data![r].Length)
                {
                    Put(sheet, A1.Cell(row + 1 + r, col + i), data[r][i]);
                }
            }
        }
        var area = new Area(row, col, row + rows, col + columns.Count - 1);
        Editor.RenameTable(Editor.MakeTable(sheet, area, true), name);
        for (var i = 0; i < columns.Count; i++)
        {
            var (c, cells) = (columns[i], new Area(row + 1, col + i, row + rows, col + i));
            if (widths)
            {
                Editor.SetWidth(sheet, col + i, col + i, c.Width);
            }
            if (c.Format is not null || c.Align is not null)
            {
                Editor.SetStyle(sheet, [cells], new StyleChange { Format = c.Format, HAlign = c.Align });
            }
            if (c.Check is { } check)
            {
                Editor.SetCheck(sheet, null, [cells], check);
            }
            if (c.Formula is { } formula)
            {
                // The rest of the column gets it by itself, and so will the rows still to come.
                Editor.SetInput(sheet, row + 1, col + i, Typed(ThisRow().Replace(formula, name + "[[#This Row],[$1]]"), row + 1, col + i));
            }
        }
        return Book.FindTable(name) ?? throw new InvalidOperationException(name);
    }

    /// <summary>A sign of colour for cells that say something; the words say it as well.</summary>
    public void Mark(Sheet sheet, Area cells, string text, int fill, int color) =>
        Editor.AddRule(sheet, [cells], new RuleDraft(RuleKind.BeginsWith) { Text = text, Look = new StyleChange { Fill = fill, Color = color } });

    public void MarkNegative(Sheet sheet, params Area[] cells) =>
        Editor.AddRule(sheet, cells, new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Less, First = "0", Look = new StyleChange { Fill = 0xFFC7CE, Color = 0x9C0006 } });

    public void MarkWhen(Sheet sheet, Area cells, string formula, int fill, int color) =>
        Editor.AddRule(sheet, [cells], new RuleDraft(RuleKind.Formula) { First = Typed(formula, cells.Row1, cells.Col1), Look = new StyleChange { Fill = fill, Color = color } });

    public CheckDraft Choice(params string[] items) => new(CheckKind.List) { Items = items, IsEnforced = false };

    public CheckDraft AnyDay => new(CheckKind.Date)
    {
        Level = CheckLevel.Ask,
        Problem = T("Ide egy nap kell, például 2026.05.14.", "A day belongs here, for example 5/14/2026."),
    };

    /// <summary>Everything fits on the width of the paper; a long list has its head on every page.</summary>
    public void Page(Sheet sheet, bool landscape, int? headRow = null) => Editor.SetPage(sheet, PageSettings.Of(sheet) with { Landscape = landscape, FitWidth = true, TitleRows = headRow is { } r ? (r - 1, r - 1) : null, Footer = T("&C&P. oldal, összesen &N", "&CPage &P of &N") });

    /// <summary>The cell one begins with on a sheet.</summary>
    public static void Start(Sheet sheet, string cell)
    {
        var (row, col) = At(cell);
        sheet.LastView = new SheetView(new CellPos(row, col), Area.Of(row, col), default, 1);
    }

    /// <summary>The finished workbook, as if it had just been opened: with nothing to undo.</summary>
    public Workbook Finish()
    {
        var book = XlsxReader.Read(XlsxWriter.Write(Book), Book.Culture);
        book.Now = Book.Now;
        return book;
    }
}
