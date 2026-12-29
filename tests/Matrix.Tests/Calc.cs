// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Tests;

/// <summary>A small workbook to try things in: cells by their names, input as the user types it.</summary>
internal sealed class Calc
{
    public Calc(string language = "en-US")
    {
        Book = Workbook.Create(CultureInfo.GetCultureInfo(language), language == "hu-HU" ? "Munka1" : "Sheet1");
        Book.Now = () => new DateTime(2026, 12, 22, 14, 30, 0);
        Ed = new Editor(Book);
    }

    /// <summary>A workbook that comes from a file.</summary>
    public Calc(Workbook book) => (Book, Ed) = (book, new Editor(book));

    public Workbook Book { get; }

    public Editor Ed { get; }

    public Sheet S => Book.Sheets[0];

    public static (int Row, int Col) At(string a1) => A1.TryCell(a1, out var r, out var c) ? (r, c) : throw new ArgumentException(a1);

    public static Area Range(string a1) => A1.TryRange(a1, out var a) ? a : throw new ArgumentException(a1);

    /// <summary>What a cell shows, as a text; sets what is typed into it.</summary>
    public string this[string a1]
    {
        get
        {
            var (r, c) = At(a1);
            return Text(S.ValueAt(r, c));
        }
        set
        {
            var (r, c) = At(a1);
            Ed.SetInput(S, r, c, value);
        }
    }

    public string Formula(string a1, Sheet? s = null)
    {
        var (r, c) = At(a1);
        return Ed.EditText(s ?? S, r, c);
    }

    public string Shown(string a1)
    {
        var (r, c) = At(a1);
        return Ed.Shown(S, r, c);
    }

    /// <summary>Fills cells row by row from a text: | between columns, / between rows.</summary>
    public Calc Fill(string from, string table)
    {
        var (r, c) = At(from);
        foreach (var (line, i) in table.Split('/').Select((x, i) => (x, i)))
        {
            foreach (var (v, j) in line.Split('|').Select((x, j) => (x.Trim(), j)))
            {
                if (v.Length > 0)
                {
                    Ed.SetInput(S, r + i, c + j, v);
                }
            }
        }
        return this;
    }

    /// <summary>The result of a formula put into a far cell; arrays as {1,2;3,4}.</summary>
    public string Run(string formula)
    {
        const int row = 200, col = 30;
        Ed.SetInput(S, row, col, formula);
        var f = S.Cells.Get(row, col)?.Formula;
        var result = f?.Filled is { IsSingle: false } a
            ? "{" + string.Join(";", Enumerable.Range(a.Row1, a.Rows).Select(r => string.Join(",", Enumerable.Range(a.Col1, a.Cols).Select(c => Text(S.ValueAt(r, c)))))) + "}"
            : Text(S.ValueAt(row, col));
        Ed.SetInput(S, row, col, "");
        return result;
    }

    /// <summary>Everything a workbook holds, as a text to compare.</summary>
    public static string State(Workbook book) => string.Join("\n", book.Sheets.Select(s => s.Name + ":" + s.Xml + "\n" + string.Join(";", s.Cells.In(Area.Whole).Where(x => !x.Cell.IsBlank || x.Cell.Style > 0).Select(x => $"{A1.Cell(x.Row, x.Col)}={x.Cell.Formula?.FileText(x.Row, x.Col)}|{x.Cell.Value}|{x.Cell.Style}")) + "\n" + string.Join(";", s.Merges.Select(m => A1.Range(m)))
        + "\n" + string.Join(";", s.Notes.All.Select(n => "note " + n.At + " " + n.Text)) + "\n" + string.Join(";", s.Links.All.Select(l => "link " + A1.Range(l.Area) + " " + l.Target)) + "\n" + string.Join(";", Drawing.Of(s).Select(d => $"picture {d.Name} {d.From} {d.To}"))
        + "\n" + string.Join(";", s.Spills.OrderBy(x => x.Key).Select(x => "~" + s.Name + "!" + A1.Cell((int)(x.Key >> 14), (int)(x.Key & 16383)) + "=" + s.ValueAt((int)(x.Key >> 14), (int)(x.Key & 16383))))
        + "\n" + string.Join(";", s.Cells.Rows().Select(r => (r.Row, Text: Line(r.Data.Props.Height, r.Data.Props.Hidden, r.Data.Props.Style, r.Data.Props.Outline, r.Data.Props.Attributes))).Where(r => r.Text.Length > 0).Select(r => $"row {r.Row + 1}{r.Text}"))
        + "\n" + string.Join(";", s.Columns.Select(x => $"columns {x.First}-{x.Last}{Line(x.Width, x.Hidden, x.Style, x.Outline, x.Attributes)}"))))
        + string.Join(";", book.Names.Select(n => n.Name + n.Text)) + "\n" + string.Join("\n", book.Tables.Select(t => t.Sheet.Name + "!" + t.Xml));

    private static string Line(double? size, bool hidden, int? style, int outline, IEnumerable<System.Xml.Linq.XAttribute>? rest) =>
        (size is null ? "" : " size " + size) + (hidden ? " hidden" : "") + (style is null ? "" : " style " + style) + (outline == 0 ? "" : " level " + outline) + string.Concat(rest?.Select(a => " " + a) ?? []);

    /// <summary>Numbers to twelve digits, so the last bits do not matter.</summary>
    public static string Text(CellValue v) => v.IsNumber ? Math.Abs(v.Number) < 1e-13 ? "0" : v.Number.ToString("G12", CultureInfo.InvariantCulture) : v.ToString();
}
